using System.Net;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Auth.Server.RateLimiting;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 6: CORS "*" on five paths only, never with credentials; the preflight answered before OpenIddict.</summary>
public sealed class McpCorsTests(PostgresFixture postgres, KeyMaterialFixture keys) : SessionTestBase(postgres, keys)
{
    public static TheoryData<string, string> CorsPaths => new()
    {
        { McpPaths.AuthorizationServerMetadata, "GET" },
        { McpPaths.OpenIdAppendedMetadata, "GET" },
        { McpPaths.OpenIdMetadata, "GET" },
        { McpPaths.Register, "POST" },
        { McpPaths.Token, "POST" },
        // The routing matches the slash form and any case, so the CORS rule must too.
        { McpPaths.Token + "/", "POST" },
        { "/AUTH/OAUTH/TOKEN", "POST" },
        { McpPaths.Register + "/", "POST" },
        { "/Auth/OAuth/Register", "POST" },
        { McpPaths.OpenIdMetadata + "/", "GET" },
        { McpPaths.AuthorizationServerMetadata + "/", "GET" },
        { McpPaths.OpenIdAppendedMetadata + "/", "GET" },
    };

    public static TheoryData<string, string> NoCorsPaths => new()
    {
        { McpPaths.Authorize, "GET" },
        { McpPaths.Authorize, "POST" },
        { McpPaths.Requests + "/abc", "GET" },
        { McpPaths.Requests + "/abc/approve", "POST" },
        { McpPaths.AccountAgents, "GET" },
        { "/auth/login", "POST" },
        { "/auth/refresh", "POST" },
        { "/auth/.well-known/jwks.json", "GET" },
        // Near misses: a suffix, a longer name, a prefix, a parent.
        { McpPaths.Token + "/x", "POST" },
        { McpPaths.Token + "s", "POST" },
        { "/x" + McpPaths.Token, "POST" },
        { McpPaths.Register + "/x", "POST" },
        { McpPaths.Register + "s", "POST" },
        { McpPaths.OpenIdMetadata + "/x", "GET" },
        { McpPaths.AuthorizationServerMetadata + "/x", "GET" },
        { "/.well-known/oauth-authorization-server", "GET" },
        { "/.well-known/oauth-protected-resource", "GET" },
        { McpPaths.OAuthPrefix, "GET" },
    };

    [Theory]
    [MemberData(nameof(CorsPaths))]
    public async Task A_cors_path_answers_star_without_credentials(string path, string method)
    {
        Factory.WithMcp();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Add("Origin", "https://inspector.example");
        if (method == "POST")
        {
            request.Content = new StringContent("", System.Text.Encoding.UTF8, path.Contains("token", StringComparison.OrdinalIgnoreCase) ? "application/x-www-form-urlencoded" : "application/json");
        }

        using var response = await Client.SendAsync(request);

        Assert.Equal("*", Single(response, "Access-Control-Allow-Origin"));
        Assert.Equal("WWW-Authenticate, Retry-After", Single(response, "Access-Control-Expose-Headers"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
    }

    [Theory]
    [MemberData(nameof(CorsPaths))]
    public async Task A_preflight_answers_204_before_openiddict(string path, string method)
    {
        Factory.WithMcp();
        using var request = new HttpRequestMessage(HttpMethod.Options, path);
        request.Headers.Add("Origin", "https://inspector.example");
        request.Headers.Add("Access-Control-Request-Method", method);
        request.Headers.Add("Access-Control-Request-Headers", "content-type");

        using var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("*", Single(response, "Access-Control-Allow-Origin"));
        Assert.Equal("GET, POST", Single(response, "Access-Control-Allow-Methods"));
        Assert.Equal("Content-Type", Single(response, "Access-Control-Allow-Headers"));
        Assert.Equal("600", Single(response, "Access-Control-Max-Age"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
        Assert.Equal("", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [MemberData(nameof(NoCorsPaths))]
    public async Task Every_other_path_has_no_cors_header(string path, string method)
    {
        Factory.WithMcp();
        foreach (var verb in new[] { method, "OPTIONS" })
        {
            using var request = new HttpRequestMessage(new HttpMethod(verb), path);
            request.Headers.Add("Origin", "https://evil.example");
            request.Headers.Add("Access-Control-Request-Method", method);

            using var response = await Client.SendAsync(request);

            Assert.DoesNotContain(response.Headers, h => h.Key.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task With_dynamic_registration_off_the_register_path_has_no_cors_header()
    {
        Factory.WithMcp(dynamicRegistration: false);
        foreach (var path in new[] { McpPaths.Register, McpPaths.Register + "/" })
        {
            foreach (var verb in new[] { "POST", "OPTIONS" })
            {
                using var request = new HttpRequestMessage(new HttpMethod(verb), path);
                request.Headers.Add("Origin", "https://inspector.example");
                request.Headers.Add("Access-Control-Request-Method", "POST");

                using var response = await Client.SendAsync(request);

                Assert.DoesNotContain(response.Headers, h => h.Key.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    [Fact]
    public async Task A_429_on_a_cors_path_carries_the_headers_and_the_oauth_shape()
    {
        Factory.WithMcp().WithSetting(RateLimitSettings.EnabledKey, "true").WithSetting("Auth:RateLimit:Register:PermitPerMinute", "1");
        await AgentFlows.RegisterAsync(Client);

        using var request = new HttpRequestMessage(HttpMethod.Post, McpPaths.Register)
        {
            Content = new StringContent(AgentFlows.RegistrationBody(), System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Origin", "https://inspector.example");
        using var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("*", Single(response, "Access-Control-Allow-Origin"));
        Assert.NotNull(response.Headers.RetryAfter);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(["error", "error_description"], body.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal("too_many_attempts", body.RootElement.GetProperty("error").GetString());
        Assert.Equal(
            "Too many requests. Retry after the number of seconds in Retry-After.",
            body.RootElement.GetProperty("error_description").GetString());
    }

    [Fact]
    public async Task With_the_feature_off_no_path_answers_cors()
    {
        foreach (var path in McpHost.OffPaths.Select(p => p.Path))
        {
            foreach (var verb in new[] { "OPTIONS", "GET", "POST" })
            {
                using var request = new HttpRequestMessage(new HttpMethod(verb), path);
                request.Headers.Add("Origin", "https://inspector.example");
                request.Headers.Add("Access-Control-Request-Method", "POST");

                using var response = await Client.SendAsync(request);

                Assert.DoesNotContain(response.Headers, h => h.Key.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    private static string Single(HttpResponseMessage response, string header) =>
        Assert.Single(response.Headers.GetValues(header));
}
