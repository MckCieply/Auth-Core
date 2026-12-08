using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 17: the code exchange.</summary>
public sealed class AgentTokenEndpointTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task The_right_form_answers_the_token_shape_with_no_cookie()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);

        using var response = await TokenAsync(CodeForm(coded));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(["access_token", "expires_in", "refresh_token", "scope", "token_type"],
            body.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal("Bearer", body.GetProperty("token_type").GetString());
        Assert.Equal(600, body.GetProperty("expires_in").GetInt32());
        Assert.Equal("reports:read", body.GetProperty("scope").GetString());
        var grant = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken));
        Assert.Equal(Clock.GetUtcNow(), grant.FirstUsedAt!.Value, TimeSpan.FromSeconds(1));
        Assert.Null((await ClientRowAsync(coded.Started.ClientId))!.RegisteredFrom);
    }

    private static readonly string[] InvalidGrantOrClient = ["invalid_grant", "invalid_client"];
    private static readonly string[] ReadOnlyPermissions = ["reports:read"];

    public static TheoryData<string, string, string, HttpStatusCode> Broken => new()
    {
        { "code_verifier", "wrong", "invalid_grant", HttpStatusCode.BadRequest },
        { "code_verifier", "", "invalid_request", HttpStatusCode.BadRequest },
        { "client_id", "", "invalid_client", HttpStatusCode.Unauthorized },   // Step 1 pins this status
        { "redirect_uri", "http://127.0.0.1:33418/other", "invalid_grant", HttpStatusCode.BadRequest },
        { "resource", "http://localhost:8080/mcp-b", "invalid_grant", HttpStatusCode.BadRequest },
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public async Task A_broken_form_is_refused_with_its_code(string field, string value, string code, HttpStatusCode status)
    {
        var (company, _, session) = await PersonAsync();
        var form = CodeForm(await CodeAsync(session, company));
        if (value.Length == 0)
        {
            form.Remove(field);
        }
        else
        {
            form[field] = value;
        }

        using var response = await TokenAsync(form);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, AgentFlows.ErrorOf(response));
        Assert.Null((await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken))).FirstUsedAt);
    }

    [Fact]
    public async Task A_code_with_another_clients_id_is_invalid_grant_or_invalid_client()
    {
        var (company, _, session) = await PersonAsync();
        var form = CodeForm(await CodeAsync(session, company));
        form["client_id"] = await RegisterAsync();

        using var response = await TokenAsync(form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(AgentFlows.ErrorOf(response), InvalidGrantOrClient);   // Step 1 pins the one 7.7.1 answers
    }

    [Fact]
    public async Task A_loopback_redirect_uri_with_another_port_is_invalid_grant()
    {
        var (company, _, session) = await PersonAsync();
        var form = CodeForm(await CodeAsync(session, company));
        form["redirect_uri"] = "http://127.0.0.1:50123/callback";

        using var response = await TokenAsync(form);

        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task A_resource_in_other_case_is_the_same_resource()
    {
        var (company, _, session) = await PersonAsync();
        var form = CodeForm(await CodeAsync(session, company));
        form["resource"] = "HTTP://LOCALHOST:8080/mcp";

        using var response = await TokenAsync(form);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_second_redemption_is_invalid_grant_and_revokes_the_first_tokens()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        Clock.Advance(TimeSpan.FromSeconds(1));

        using var second = await TokenAsync(CodeForm(coded));
        using var refresh = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);

        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(second));
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(refresh));
    }

    [Fact]
    public async Task A_code_older_than_five_minutes_is_invalid_grant()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        Clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));

        using var response = await TokenAsync(CodeForm(coded));

        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task The_password_grant_is_unsupported_here()
    {
        using var response = await TokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "password", ["username"] = "boss@acme.test", ["password"] = UserPassword, ["client_id"] = "x",
        });

        Assert.Equal("unsupported_grant_type", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task A_json_body_is_invalid_request()
    {
        using var content = new StringContent("""{"grant_type":"authorization_code"}""", Encoding.UTF8, "application/json");
        using var response = await Agent.PostAsync("/auth/oauth/token", content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_request", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task A_duplicated_parameter_is_invalid_request()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var text = string.Join("&", CodeForm(coded).Select(p => p.Key + "=" + Uri.EscapeDataString(p.Value))) + "&client_id=x";
        using var content = new StringContent(text, Encoding.UTF8, "application/x-www-form-urlencoded");

        using var response = await Agent.PostAsync("/auth/oauth/token", content, TestContext.Current.CancellationToken);

        Assert.Equal("invalid_request", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task A_body_over_8_kib_is_invalid_request()
    {
        using var content = new StringContent("grant_type=refresh_token&refresh_token=" + new string('a', 8 * 1024), Encoding.UTF8,
            "application/x-www-form-urlencoded");

        using var response = await Agent.PostAsync("/auth/oauth/token", content, TestContext.Current.CancellationToken);

        Assert.Equal("invalid_request", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task Client_id_only_in_a_basic_header_is_invalid_client()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var form = CodeForm(coded);
        form.Remove("client_id");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/auth/oauth/token") { Content = new FormUrlEncodedContent(form) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(Uri.EscapeDataString(coded.Started.ClientId) + ":")));

        using var response = await Agent.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("invalid_client", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task Basic_and_client_id_in_the_form_works()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/auth/oauth/token") { Content = new FormUrlEncodedContent(CodeForm(coded)) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(Uri.EscapeDataString(coded.Started.ClientId) + ":")));

        using var response = await Agent.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_blocked_client_is_invalid_client()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        await InDbAsync(db => db.AgentClients.ExecuteUpdateAsync(s => s.SetProperty(c => c.BlockedAt, Clock.GetUtcNow()),
            TestContext.Current.CancellationToken));

        using var response = await TokenAsync(CodeForm(coded));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("invalid_client", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task A_person_refresh_token_is_invalid_grant()
    {
        var (_, _, session) = await PersonAsync();
        var client = await RegisterAsync();

        using var response = await RefreshAsync(session.RefreshToken, client);

        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task The_scope_member_names_the_tokens_permissions_and_a_narrowed_refresh_names_the_narrowed_set()
    {
        var (company, _, session) = await PersonAsync("member@acme.test", "reports:read", "reports:approve");
        var coded = await CodeAsync(session, company, null, "reports:read", "reports:approve");

        using var first = await TokenAsync(CodeForm(coded));
        var body = await first.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(["reports:approve", "reports:read"],
            body.GetProperty("scope").GetString()!.Split(' ').Order(StringComparer.Ordinal));

        using var narrowed = await RefreshAsync(body.GetProperty("refresh_token").GetString()!, coded.Started.ClientId, scope: "reports:read");

        Assert.Equal(HttpStatusCode.OK, narrowed.StatusCode);
        var narrowedBody = await narrowed.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("reports:read", narrowedBody.GetProperty("scope").GetString());
    }

    [Fact]
    public async Task A_refresh_cannot_widen_the_scope()
    {
        var (company, _, session) = await PersonAsync("member@acme.test", "reports:read", "reports:approve");
        var coded = await CodeAsync(session, company, null, "reports:read");
        using var first = await TokenAsync(CodeForm(coded));
        var body = await first.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

        using var widened = await RefreshAsync(body.GetProperty("refresh_token").GetString()!, coded.Started.ClientId, scope: "reports:read reports:approve");

        Assert.Equal(HttpStatusCode.BadRequest, widened.StatusCode);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(widened));   // OpenIddict: the scope is outside the authorization
    }

    [Fact]
    public async Task After_a_narrowed_refresh_the_full_grant_can_be_asked_for_again()
    {
        var (company, _, session) = await PersonAsync("member@acme.test", "reports:read", "reports:approve");
        var coded = await CodeAsync(session, company, null, "reports:read", "reports:approve");
        using var first = await TokenAsync(CodeForm(coded));
        var firstBody = await first.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        using var narrowed = await RefreshAsync(firstBody.GetProperty("refresh_token").GetString()!, coded.Started.ClientId, scope: "reports:read");
        var narrowedBody = await narrowed.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("reports:read", narrowedBody.GetProperty("scope").GetString());

        using var full = await RefreshAsync(narrowedBody.GetProperty("refresh_token").GetString()!, coded.Started.ClientId, scope: "reports:read reports:approve");

        Assert.Equal(HttpStatusCode.OK, full.StatusCode);
        var fullBody = await full.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(["reports:approve", "reports:read"],
            fullBody.GetProperty("scope").GetString()!.Split(' ').Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_scope_beyond_the_grant_is_invalid_scope_even_when_the_authorization_is_wider()
    {
        var (company, _, session) = await PersonAsync("member@acme.test", "reports:read", "reports:approve");
        var coded = await CodeAsync(session, company, null, "reports:read", "reports:approve");
        using var first = await TokenAsync(CodeForm(coded));
        var body = await first.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        await InDbAsync(db => db.AgentGrants.ExecuteUpdateAsync(
            s => s.SetProperty(g => g.Permissions, ReadOnlyPermissions), TestContext.Current.CancellationToken));

        using var widened = await RefreshAsync(body.GetProperty("refresh_token").GetString()!, coded.Started.ClientId, scope: "reports:read reports:approve");

        Assert.Equal(HttpStatusCode.BadRequest, widened.StatusCode);
        Assert.Equal("invalid_scope", AgentFlows.ErrorOf(widened));
        var grant = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken));
        Assert.Null(grant.RevokedAt);
    }
}
