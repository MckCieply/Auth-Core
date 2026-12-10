using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;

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
        // expires_in is the lifetime the JWT itself carries (both come from TokenOptions.AccessTokenLifetime).
        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(body.GetProperty("access_token").GetString());
        Assert.Equal(body.GetProperty("expires_in").GetInt64(), jwt.GetPayloadValue<long>("exp") - jwt.GetPayloadValue<long>("iat"));
        Assert.Equal("reports:read", body.GetProperty("scope").GetString());
        var grant = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken));
        Assert.Equal(Clock.GetUtcNow(), grant.FirstUsedAt!.Value, TimeSpan.FromSeconds(1));
        Assert.Null((await ClientRowAsync(coded.Started.ClientId))!.RegisteredFrom);
    }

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
    public async Task A_code_with_another_clients_id_is_invalid_grant()
    {
        var (company, _, session) = await PersonAsync();
        var form = CodeForm(await CodeAsync(session, company));
        form["client_id"] = await RegisterAsync();

        using var response = await TokenAsync(form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(response));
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

    [Theory]
    [InlineData("client_id=x")]
    [InlineData("resource=http%3A%2F%2Flocalhost%3A8080%2Fmcp")]
    [InlineData("code_verifier=x")]
    public async Task A_duplicated_parameter_is_invalid_request(string second)
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var text = string.Join("&", CodeForm(coded).Select(p => p.Key + "=" + Uri.EscapeDataString(p.Value))) + "&" + second;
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
    public async Task A_chunked_body_over_8_KiB_is_invalid_request()
    {
        // Spec 0023: "a body of at most 8 KiB"; the spec is silent on Content-Length, so a body without one is judged by the bytes it sends.
        using var content = new UnsizedFormContent(Encoding.UTF8.GetBytes("grant_type=refresh_token&refresh_token=" + new string('a', 8 * 1024)));

        using var response = await Agent.PostAsync("/auth/oauth/token", content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_request", AgentFlows.ErrorOf(response));
    }

    /// <summary>A form body of unknown length, which HttpClient sends with <c>Transfer-Encoding: chunked</c>.</summary>
    private sealed class UnsizedFormContent : HttpContent
    {
        private readonly byte[] _bytes;

        public UnsizedFormContent(byte[] bytes)
        {
            _bytes = bytes;
            Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(_bytes, 0, _bytes.Length);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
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
        Assert.Equal("invalid_scope", AgentFlows.ErrorOf(widened));   // the scope is outside what the refresh token was granted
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
        var before = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken));

        using var widened = await RefreshAsync(body.GetProperty("refresh_token").GetString()!, coded.Started.ClientId, scope: "reports:read reports:approve");

        Assert.Equal(HttpStatusCode.BadRequest, widened.StatusCode);
        Assert.Equal("invalid_scope", AgentFlows.ErrorOf(widened));
        var grant = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken));
        Assert.Null(grant.RevokedAt);
        Assert.Equal(before.LastUsedAt, grant.LastUsedAt);
        // The refused refresh left the grant working: a narrower scope still refreshes.
        using var narrower = await RefreshAsync(body.GetProperty("refresh_token").GetString()!, coded.Started.ClientId, scope: "reports:read");
        Assert.Equal(HttpStatusCode.OK, narrower.StatusCode);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("   ")]
    public async Task A_scope_of_spaces_only_is_invalid_scope(string scope)
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        using var first = await TokenAsync(CodeForm(coded));
        var body = await first.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

        using var refused = await RefreshAsync(body.GetProperty("refresh_token").GetString()!, coded.Started.ClientId, scope: scope);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("invalid_scope", AgentFlows.ErrorOf(refused));
        Assert.Null((await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken))).RevokedAt);
    }

    // Pen-test fix N1: a refresh may repeat the scope of the original request, as RFC 6749 section 6 allows. offline_access and the OpenID
    // Connect names are dropped as authorize drops them; a name that was never consented is still refused.
    [Fact]
    public async Task A_refresh_that_repeats_offline_access_narrows_to_the_permissions_it_names()
    {
        var (company, _, session) = await PersonAsync("member@acme.test", "reports:read", "reports:approve");
        var coded = await CodeAsync(session, company, null, "reports:read", "reports:approve");
        var tokens = await TokensAsync(coded);

        using var response = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId, scope: "offline_access reports:read");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("reports:read", body.GetProperty("scope").GetString());
        Assert.False(body.TryGetProperty("id_token", out _));
    }

    [Theory]
    [InlineData("openid offline_access")]
    [InlineData("openid")]
    [InlineData("offline_access")]
    [InlineData("openid profile email address phone offline_access")]
    public async Task A_refresh_whose_scope_is_empty_after_the_drop_gets_the_full_grant_and_no_id_token(string scope)
    {
        var (company, _, session) = await PersonAsync("member@acme.test", "reports:read", "reports:approve");
        var coded = await CodeAsync(session, company, null, "reports:read", "reports:approve");
        var tokens = await TokensAsync(coded);

        using var response = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId, scope: scope);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(["reports:approve", "reports:read"], body.GetProperty("scope").GetString()!.Split(' ').Order(StringComparer.Ordinal));
        Assert.False(body.TryGetProperty("id_token", out _));
    }

    [Theory]
    [InlineData("reports:approve")]
    [InlineData("offline_access reports:approve")]
    [InlineData("openid reports:read reports:approve")]
    public async Task A_refresh_naming_a_permission_never_consented_is_still_invalid_scope(string scope)
    {
        var (company, _, session) = await PersonAsync("member@acme.test", "reports:read", "reports:approve");
        var coded = await CodeAsync(session, company, null, "reports:read");
        var tokens = await TokensAsync(coded);

        using var response = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId, scope: scope);

        // RFC 6749 sections 5.2 and 6: a scope beyond what was granted is invalid_scope, not OpenIddict's invalid_grant (ID2052).
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_scope", AgentFlows.ErrorOf(response));
        Assert.Null((await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken))).RevokedAt);
    }

    [Fact]
    public async Task After_a_refresh_that_repeated_offline_access_the_next_one_can_ask_for_the_whole_grant()
    {
        var (company, _, session) = await PersonAsync("member@acme.test", "reports:read", "reports:approve");
        var coded = await CodeAsync(session, company, null, "reports:read", "reports:approve");
        var tokens = await TokensAsync(coded);
        using var narrowed = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId, scope: "offline_access reports:read");
        var narrowedBody = await narrowed.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("reports:read", narrowedBody.GetProperty("scope").GetString());

        using var full = await RefreshAsync(narrowedBody.GetProperty("refresh_token").GetString()!, coded.Started.ClientId);

        Assert.Equal(HttpStatusCode.OK, full.StatusCode);
        var fullBody = await full.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(["reports:approve", "reports:read"], fullBody.GetProperty("scope").GetString()!.Split(' ').Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("openid", null)]
    [InlineData("offline_access", null)]
    [InlineData("openid  offline_access ", null)]
    [InlineData("openid profile email address phone offline_access", null)]
    [InlineData("a b", "a b")]
    [InlineData("offline_access a openid b", "a b")]
    [InlineData("a a b", "a b")]
    [InlineData("b a", "b a")]
    [InlineData("openid  a ", "a")]
    [InlineData("  ", "  ")]
    public void WithoutDropped_keeps_names_in_order_once_and_gives_null_when_nothing_is_left(string scope, string? expected) =>
        Assert.Equal(expected, AgentScopes.WithoutDropped(scope));

    // Pen-test fix WB-1 (spec 0023 line 102, Decision 15): an agent never gets an ID token, however it words its scope.
    [Fact]
    public async Task A_code_exchange_after_a_scope_with_openid_answers_no_id_token_and_the_access_token_scope_never_holds_openid()
    {
        var (company, _, session) = await PersonAsync();
        var query = Query(await RegisterAsync()) with { Scope = "openid offline_access reports:read" };
        var coded = await CodeAsync(session, company, query);

        using var response = await TokenAsync(CodeForm(coded));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.False(body.TryGetProperty("id_token", out _));
        Assert.Equal("reports:read", body.GetProperty("scope").GetString());
        Assert.Equal("reports:read", AccessTokens.Payload(body.GetProperty("access_token").GetString()!)["scope"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_refresh_after_a_scope_with_openid_answers_no_id_token_and_the_access_token_scope_never_holds_openid()
    {
        var (company, _, session) = await PersonAsync();
        var query = Query(await RegisterAsync()) with { Scope = "openid reports:read" };
        var coded = await CodeAsync(session, company, query);
        var tokens = await TokensAsync(coded);

        // Twice, so the refresh token of a refresh is tried as well: the principal it carries must not bring openid back.
        var refresh = tokens.RefreshToken;
        for (var i = 0; i < 2; i++)
        {
            using var response = await RefreshAsync(refresh, coded.Started.ClientId);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
            Assert.False(body.TryGetProperty("id_token", out _));
            Assert.Equal("reports:read", AccessTokens.Payload(body.GetProperty("access_token").GetString()!)["scope"]!.GetValue<string>());
            refresh = body.GetProperty("refresh_token").GetString()!;
        }
    }

    [Fact]
    public async Task A_grant_with_an_empty_permission_set_answers_no_id_token_even_when_openid_is_asked_for()
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read");
        var query = Query(await RegisterAsync()) with { Scope = "openid reports:read" };
        var coded = await CodeAsync(session, company, query);
        var tokens = await TokensAsync(coded);
        await SetRoleInAsync(userId, company, await AddRoleAsync(company, "None", "templates:manage"));

        using var response = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId, scope: "openid");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.False(body.TryGetProperty("id_token", out _));
        Assert.Equal(string.Empty, AccessTokens.Payload(body.GetProperty("access_token").GetString()!)["scope"]?.GetValue<string>() ?? string.Empty);
    }

    /// <summary>Spec 0023, criterion 6 last sentence: a person's auth_rt cookie and Bearer token change nothing at the token endpoint.</summary>
    [Fact]
    public async Task The_token_endpoint_ignores_an_auth_rt_cookie_and_an_authorization_header()
    {
        var (company, owner, session) = await PersonAsync();
        // The credentials are another person's, in another company: taking the identity from either would change the token's claims.
        var (strangerCompany, stranger, strangerSession) = await PersonAsync("stranger@acme.test");

        async Task<HttpResponseMessage> ExchangeAsync(Coded coded, bool withCredentials, bool broken)
        {
            var form = CodeForm(coded);
            if (broken)
            {
                form["code_verifier"] = "wrong";
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, McpPaths.Token) { Content = new FormUrlEncodedContent(form) };
            if (withCredentials)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", strangerSession.AccessToken);
                request.Headers.TryAddWithoutValidation("Cookie", $"{SessionApi.CookieName}={strangerSession.RefreshToken}");
            }

            return await Agent.SendAsync(request, TestContext.Current.CancellationToken);
        }

        // A refused exchange: the same status, the same body, and no cookie set or cleared, with and without the person's credentials.
        using var plainRefused = await ExchangeAsync(await CodeAsync(session, company), withCredentials: false, broken: true);
        using var credentialRefused = await ExchangeAsync(await CodeAsync(session, company), withCredentials: true, broken: true);
        Assert.Equal(HttpStatusCode.BadRequest, plainRefused.StatusCode);
        Assert.Equal(plainRefused.StatusCode, credentialRefused.StatusCode);
        Assert.Equal(
            await plainRefused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            await credentialRefused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.False(credentialRefused.Headers.Contains("Set-Cookie"));
        Assert.False(credentialRefused.Headers.Contains("WWW-Authenticate"));

        // A good exchange: the same shape and the agent's own claims, not the person's session; the cookie is not touched.
        using var plain = await ExchangeAsync(await CodeAsync(session, company), withCredentials: false, broken: false);
        using var credential = await ExchangeAsync(await CodeAsync(session, company), withCredentials: true, broken: false);
        Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
        Assert.Equal(HttpStatusCode.OK, credential.StatusCode);
        Assert.False(credential.Headers.Contains("Set-Cookie"));
        var plainBody = await plain.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var credentialBody = await credential.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(
            plainBody.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal),
            credentialBody.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(plainBody.GetProperty("scope").GetString(), credentialBody.GetProperty("scope").GetString());
        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(credentialBody.GetProperty("access_token").GetString());
        Assert.NotNull(jwt.GetClaim("grant_id"));
        // The agent's own identity: the grant's person and company, as in the token with no credentials, never the stranger's.
        var plainJwt = new JsonWebTokenHandler().ReadJsonWebToken(plainBody.GetProperty("access_token").GetString());
        Assert.Equal(owner.ToString(), jwt.GetClaim("sub").Value);
        Assert.Equal(plainJwt.GetClaim("sub").Value, jwt.GetClaim("sub").Value);
        Assert.Equal(company.ToString(), jwt.GetClaim("org_id").Value);
        Assert.Equal(plainJwt.GetClaim("org_id").Value, jwt.GetClaim("org_id").Value);
        Assert.NotEqual(stranger.ToString(), jwt.GetClaim("sub").Value);
        Assert.NotEqual(strangerCompany.ToString(), jwt.GetClaim("org_id").Value);
        Assert.NotEqual(strangerSession.AccessToken, credentialBody.GetProperty("access_token").GetString());
        Assert.NotEqual(strangerSession.RefreshToken, credentialBody.GetProperty("refresh_token").GetString());
    }
}
