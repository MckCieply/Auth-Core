using System.Net;
using System.Text.RegularExpressions;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 7: dynamic registration, each broken rule with its code, the shape of a 201.</summary>
public sealed partial class ClientRegistrationTests(PostgresFixture postgres, KeyMaterialFixture keys) : AuditTestBase(postgres, keys)
{
    public static TheoryData<string, string> Broken => new()
    {
        { AgentFlows.RegistrationBody(redirects: ["javascript:alert(1)"]), "invalid_redirect_uri" },
        { AgentFlows.RegistrationBody(redirects: ["myapp:/callback"]), "invalid_redirect_uri" },
        { AgentFlows.RegistrationBody(redirects: ["http://example.com/callback"]), "invalid_redirect_uri" },
        { AgentFlows.RegistrationBody(redirects: ["https://agent.example/cb#x"]), "invalid_redirect_uri" },
        { AgentFlows.RegistrationBody(redirects: ["http://[fe80::1%25eth0]/cb"]), "invalid_redirect_uri" },
        { AgentFlows.RegistrationBody(redirects: ["https://agent.exämple/cb"]), "invalid_redirect_uri" },
        { AgentFlows.RegistrationBody(redirects: Enumerable.Range(1, 6).Select(i => $"http://127.0.0.1/cb{i}").ToArray()), "invalid_redirect_uri" },
        { AgentFlows.RegistrationBody(redirects: []), "invalid_redirect_uri" },
        { AgentFlows.RegistrationBody(applicationType: "web"), "invalid_redirect_uri" },
        { AgentFlows.RegistrationBody(name: new string('a', AgentClient.NameMaxLength + 1)), "invalid_client_metadata" },
        // 51 text elements, 102 code points: the column counts code points, so this name would not fit (P1-10).
        { AgentFlows.RegistrationBody(name: string.Concat(Enumerable.Repeat("a\u0332", 51))), "invalid_client_metadata" },
        { AgentFlows.RegistrationBody(name: "Notes\u202eofficial"), "invalid_client_metadata" },
        { AgentFlows.RegistrationBody(name: "Notes\nofficial"), "invalid_client_metadata" },
        // The marks that only steer the direction of text: left-to-right, right-to-left, Arabic letter mark.
        { AgentFlows.RegistrationBody(name: "Notes\u200eofficial"), "invalid_client_metadata" },
        { AgentFlows.RegistrationBody(name: "Notes\u200fofficial"), "invalid_client_metadata" },
        { AgentFlows.RegistrationBody(name: "Notes\u061cofficial"), "invalid_client_metadata" },
        { AgentFlows.RegistrationBody(name: ""), "invalid_client_metadata" },
        // A name that renders as nothing (pen test N2): invisible characters only, or no letter or digit.
        { AgentFlows.RegistrationBody(name: "\u200b"), "invalid_client_metadata" },
        { AgentFlows.RegistrationBody(name: "\u3164\u3164"), "invalid_client_metadata" },
        { AgentFlows.RegistrationBody(name: "   "), "invalid_client_metadata" },
        { AgentFlows.RegistrationBody(applicationType: null), "invalid_client_metadata" },
        { AgentFlows.RegistrationBody(applicationType: "desktop"), "invalid_client_metadata" },
        { AgentFlows.RegistrationBody(clientUri: "http://agent.example"), "invalid_client_metadata" },
        { AgentFlows.RegistrationBody(redirects: ["https://agent.example./cb"]), "invalid_redirect_uri" },
        { AgentFlows.RegistrationBody(clientUri: "https://agent.example./"), "invalid_client_metadata" },
        { """{"client_name":"a","redirect_uris":["http://127.0.0.1/cb"],"application_type":"native","grant_types":["password"]}""", "invalid_client_metadata" },
        { """{"client_name":"a","redirect_uris":["http://127.0.0.1/cb"],"application_type":"native","response_types":["token"]}""", "invalid_client_metadata" },
        { """["not an object"]""", "invalid_client_metadata" },
        { """{"client_name":"a","redirect_uris":"http://127.0.0.1/cb","application_type":"native"}""", "invalid_client_metadata" },
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public async Task A_broken_rule_is_refused_with_its_code(string body, string code)
    {
        Factory.WithMcp();

        var (response, json) = await AgentFlows.RegisterAsync(Client, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, json.GetProperty("error").GetString());
        Assert.True(json.TryGetProperty("error_description", out _));
        Assert.False(json.TryGetProperty("docs_url", out _));
        Assert.Equal(0, await InDbAsync(db => db.AgentClients.CountAsync()));
    }

    [Fact]
    public async Task A_name_of_the_column_width_is_stored()
    {
        Factory.WithMcp();
        var name = new string('a', AgentClient.NameMaxLength);

        var (response, json) = await AgentFlows.RegisterAsync(Client, AgentFlows.RegistrationBody(name: name));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(name, json.GetProperty("client_name").GetString());
        Assert.Equal(name, await InDbAsync(db => db.AgentClients.Select(c => c.Name).SingleAsync()));
    }

    [Fact]
    public async Task A_body_over_8_KiB_is_refused()
    {
        Factory.WithMcp();

        var (response, json) = await AgentFlows.RegisterAsync(Client, AgentFlows.RegistrationBody(clientUri: "https://agent.example/" + new string('a', 8200)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_client_metadata", json.GetProperty("error").GetString());
        Assert.False(json.TryGetProperty("docs_url", out _));
        Assert.Equal(0, await InDbAsync(db => db.AgentClients.CountAsync()));
    }

    [Fact]
    public async Task A_blocked_host_is_refused()
    {
        Factory.WithMcp();
        await InDbAsync(db =>
        {
            db.AgentClientHostBlocks.Add(new AgentClientHostBlock { Host = "agent.example", BlockedAt = DateTimeOffset.UtcNow });
            return db.SaveChangesAsync();
        });

        var (response, json) = await AgentFlows.RegisterAsync(Client, AgentFlows.RegistrationBody(redirects: ["https://agent.example/cb"]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_client_metadata", json.GetProperty("error").GetString());
    }

    [Fact]
    public async Task A_blocked_host_is_found_through_its_dotted_and_upper_case_forms_and_a_dotted_entry()
    {
        Factory.WithMcp();
        await InDbAsync(db =>
        {
            db.AgentClientHostBlocks.AddRange(
                new AgentClientHostBlock { Host = "agent.example", BlockedAt = DateTimeOffset.UtcNow },
                new AgentClientHostBlock { Host = "typed.example.", BlockedAt = DateTimeOffset.UtcNow });
            return db.SaveChangesAsync();
        });

        using var scope = Factory.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<Auth.Server.Agents.AgentClientStore>();
        var ct = TestContext.Current.CancellationToken;

        Assert.True(await store.IsHostBlockedAsync("agent.example", ct));
        Assert.True(await store.IsHostBlockedAsync("agent.example.", ct));
        Assert.True(await store.IsHostBlockedAsync("AGENT.Example.", ct));
        Assert.True(await store.IsHostBlockedAsync("typed.example", ct));
        Assert.True(await store.IsHostBlockedAsync("typed.example.", ct));
        Assert.False(await store.IsHostBlockedAsync("other.example.", ct));
    }

    [Fact]
    public async Task A_client_uri_on_a_blocked_host_is_refused()
    {
        Factory.WithMcp();
        await InDbAsync(db =>
        {
            db.AgentClientHostBlocks.Add(new AgentClientHostBlock { Host = "agent.example", BlockedAt = DateTimeOffset.UtcNow });
            return db.SaveChangesAsync();
        });

        var (response, json) = await AgentFlows.RegisterAsync(Client, AgentFlows.RegistrationBody(clientUri: "https://agent.example/"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_client_metadata", json.GetProperty("error").GetString());
    }

    [Fact]
    public async Task A_charset_other_than_utf8_is_415_in_the_API_shape_ruling_C7_415()
    {
        Factory.WithMcp();
        using var content = new StringContent(AgentFlows.RegistrationBody(), System.Text.Encoding.UTF8);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json") { CharSet = "utf-16" };

        using var response = await Client.PostAsync("/auth/oauth/register", content);
        var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal("unsupported_media_type", json.GetProperty("error").GetString());
        Assert.True(json.TryGetProperty("docs_url", out _));
        Assert.Equal(0, await InDbAsync(db => db.AgentClients.CountAsync()));
    }

    [Fact]
    public async Task A_valid_body_answers_201_with_the_shape_and_auth_method_none()
    {
        Factory.WithMcp();
        var body = """{"client_name":"Test agent","redirect_uris":["http://127.0.0.1:33418/callback"],"application_type":"native","token_endpoint_auth_method":"client_secret_basic","logo_uri":"https://agent.example/logo.png"}""";

        var (response, json) = await AgentFlows.RegisterAsync(Client, body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        Assert.Equal(
            ["client_id", "client_id_issued_at", "client_name", "redirect_uris", "application_type", "grant_types", "response_types", "token_endpoint_auth_method"],
            json.EnumerateObject().Select(p => p.Name));
        var clientId = json.GetProperty("client_id").GetString()!;
        Assert.Matches(ClientIdShape(), clientId);
        Assert.Equal("none", json.GetProperty("token_endpoint_auth_method").GetString());
        Assert.Equal(["authorization_code", "refresh_token"], json.GetProperty("grant_types").EnumerateArray().Select(e => e.GetString()));

        var stored = await InDbAsync(db => db.AgentClients.AsNoTracking().SingleAsync());
        Assert.Equal(clientId, stored.ClientId);
        Assert.Equal(AgentClient.Dynamic, stored.Method);
        Assert.NotNull(stored.RegisteredFrom);

        using var scope = Factory.Services.CreateScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var application = (await applications.FindByClientIdAsync(clientId))!;
        Assert.Equal(OpenIddictConstants.ClientTypes.Public, await applications.GetClientTypeAsync(application));
        Assert.Equal(OpenIddictConstants.ConsentTypes.Explicit, await applications.GetConsentTypeAsync(application));
        Assert.Equal(["http://127.0.0.1:33418/callback"], await applications.GetRedirectUrisAsync(application));
        Assert.Equal(
            new[]
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization, OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode, OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
            }.Order(StringComparer.Ordinal),
            (await applications.GetPermissionsAsync(application)).Order(StringComparer.Ordinal));
        Assert.Equal(0, await InDbAsync(db => db.Database.SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM "OpenIddictApplications" WHERE "ClientSecret" IS NOT NULL""").SingleAsync()));
    }

    [Fact]
    public async Task Registration_is_unmapped_while_dynamic_registration_is_off()
    {
        Factory.WithMcp(dynamicRegistration: false);

        using var expected = await Client.PostAsync("/auth/no-such-path", new StringContent(AgentFlows.RegistrationBody(), System.Text.Encoding.UTF8, "application/json"));
        var (actual, _) = await AgentFlows.RegisterAsync(Client);
        var (slash, _) = await AgentFlows.RegisterAsync(Client, path: "/auth/oauth/register/");

        Assert.Equal(await McpHost.FingerprintAsync(expected), await McpHost.FingerprintAsync(actual));
        Assert.Equal(await McpHost.FingerprintAsync(expected), await McpHost.FingerprintAsync(slash));
    }

    [Fact]
    public async Task A_body_that_is_not_declared_as_JSON_is_refused()
    {
        Factory.WithMcp();

        using var response = await Client.PostAsync(
            "/auth/oauth/register", new StringContent(AgentFlows.RegistrationBody(), System.Text.Encoding.UTF8, "text/plain"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("invalid_client_metadata", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, await InDbAsync(db => db.AgentClients.CountAsync()));
    }

    [Fact]
    public async Task The_slash_form_of_the_register_path_answers_like_the_path_while_on()
    {
        Factory.WithMcp();

        var (plain, _) = await AgentFlows.RegisterAsync(Client);
        var (slash, _) = await AgentFlows.RegisterAsync(Client, path: "/auth/oauth/register/");

        Assert.Equal(HttpStatusCode.Created, plain.StatusCode);
        Assert.Equal(HttpStatusCode.Created, slash.StatusCode);   // pinned: routing matches the slash form, so it registers like the plain path
    }

    [GeneratedRegex("^[a-z0-9]{24}$")]
    private static partial Regex ClientIdShape();
}
