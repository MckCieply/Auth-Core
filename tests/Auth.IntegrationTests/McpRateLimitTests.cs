using System.Net;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Auth.Server.Audit;
using Auth.Server.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 26: the register policy, the OAuth shape of a 429, rate_limit.hit.</summary>
public sealed class McpRateLimitTests(PostgresFixture postgres, KeyMaterialFixture keys) : AuditTestBase(postgres, keys)
{
    [Fact]
    public async Task The_eleventh_registration_in_a_minute_is_429()
    {
        Factory.WithMcp().WithSetting(RateLimitSettings.EnabledKey, "true");

        for (var i = 0; i < 10; i++)
        {
            var (ok, _) = await AgentFlows.RegisterAsync(Client);
            Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        }

        var (limited, json) = await AgentFlows.RegisterAsync(Client);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("too_many_attempts", json.GetProperty("error").GetString());
        Assert.True(json.TryGetProperty("error_description", out _));
        Assert.False(json.TryGetProperty("docs_url", out _));
        Assert.Equal(1, await InDbAsync(db => db.AuditEvents.CountAsync(e => e.Kind == AuditKinds.RateLimitHit)));
    }

    [Theory]
    [InlineData("/auth/oauth/authorize", "GET", "Auth:RateLimit:Login:PermitPerMinute")]
    [InlineData("/auth/oauth/authorize", "POST", "Auth:RateLimit:Login:PermitPerMinute")]
    [InlineData("/auth/oauth/token", "POST", "Auth:RateLimit:Refresh:PermitPerMinute")]
    [InlineData("/auth/oauth/token/", "POST", "Auth:RateLimit:Refresh:PermitPerMinute")]
    [InlineData("/.well-known/oauth-authorization-server/auth", "GET", "Auth:RateLimit:General:PermitPerMinute")]
    public async Task Each_oauth_path_is_limited_by_its_policy_in_the_oauth_shape(string path, string method, string key)
    {
        Factory.WithMcp().WithSetting(RateLimitSettings.EnabledKey, "true").WithSetting(key, "1");

        using var first = await Client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));
        using var second = await Client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        using var body = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal(["error", "error_description"], body.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal("too_many_attempts", body.RootElement.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("/auth/oauth/register")]
    [InlineData("/auth/oauth/register/")]
    public async Task With_dynamic_registration_off_the_unmapped_register_path_keeps_the_json_api_shape(string path)
    {
        Factory.WithMcp(dynamicRegistration: false).WithSetting(RateLimitSettings.EnabledKey, "true")
            .WithSetting(RateLimitSettings.PermitKey(RatePolicy.Register), "1");

        await Client.PostAsync(path, new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
        using var second = await Client.PostAsync(path, new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Contains("\"retry_after_seconds\"", await second.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_approval_api_keeps_the_json_api_shape()
    {
        Factory.WithMcp().WithSetting(RateLimitSettings.EnabledKey, "true").WithSetting("Auth:RateLimit:General:PermitPerMinute", "1");

        await Client.GetAsync(McpPaths.Requests + "/abc");
        using var second = await Client.GetAsync(McpPaths.Requests + "/abc");

        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Contains("\"retry_after_seconds\"", await second.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_the_feature_off_the_oauth_paths_are_general_and_keep_the_json_api_shape()
    {
        Factory.WithSetting(RateLimitSettings.EnabledKey, "true").WithSetting("Auth:RateLimit:General:PermitPerMinute", "1");

        await Client.PostAsync(McpPaths.Register, new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
        using var second = await Client.PostAsync(McpPaths.Register, new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Contains("\"retry_after_seconds\"", await second.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
