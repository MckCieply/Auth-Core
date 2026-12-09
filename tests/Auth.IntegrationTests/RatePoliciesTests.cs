using Auth.Server.RateLimiting;
using Microsoft.AspNetCore.Http;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 26 (unit): each path of the spec under its policy, on and off.</summary>
public sealed class RatePoliciesTests
{
    [Theory]
    [InlineData("POST", "/auth/oauth/register", RatePolicy.Register)]
    [InlineData("POST", "/auth/oauth/register/", RatePolicy.Register)]
    [InlineData("GET", "/auth/oauth/authorize", RatePolicy.Login)]
    [InlineData("POST", "/auth/oauth/authorize", RatePolicy.Login)]
    [InlineData("POST", "/auth/oauth/token", RatePolicy.Refresh)]
    [InlineData("POST", "/AUTH/OAUTH/TOKEN/", RatePolicy.Refresh)]
    [InlineData("GET", "/auth/oauth/register", RatePolicy.General)]
    [InlineData("DELETE", "/auth/oauth/register", RatePolicy.General)]
    [InlineData("GET", "/auth/oauth/token", RatePolicy.General)]
    [InlineData("GET", "/auth/oauth/requests/abc", RatePolicy.General)]
    [InlineData("POST", "/auth/oauth/requests/abc/approve", RatePolicy.General)]
    [InlineData("POST", "/auth/oauth/requests/abc/deny", RatePolicy.General)]
    [InlineData("GET", "/auth/account/agents", RatePolicy.General)]
    [InlineData("DELETE", "/auth/org/agents/abc", RatePolicy.General)]
    [InlineData("GET", "/auth/.well-known/openid-configuration", RatePolicy.General)]
    [InlineData("GET", "/.well-known/oauth-authorization-server/auth", RatePolicy.General)]
    [InlineData("GET", "/.well-known/openid-configuration/auth", RatePolicy.General)]
    [InlineData("OPTIONS", "/.well-known/openid-configuration/auth", RatePolicy.General)]
    public void With_the_feature_on_each_path_has_its_policy(string method, string path, RatePolicy policy) =>
        Assert.Equal(policy, RatePolicies.Classify(method, new PathString(path), apiKeysOn: false, mcpOn: true));

    [Theory]
    [InlineData("POST", "/auth/oauth/register", RatePolicy.General)]
    [InlineData("GET", "/auth/oauth/authorize", RatePolicy.General)]
    [InlineData("POST", "/auth/oauth/token", RatePolicy.General)]
    [InlineData("GET", "/.well-known/oauth-authorization-server/auth", null)]
    [InlineData("GET", "/.well-known/openid-configuration/auth", null)]
    public void With_the_feature_off_each_path_is_classified_as_unmapped(string method, string path, RatePolicy? policy) =>
        Assert.Equal(policy, RatePolicies.Classify(method, new PathString(path), apiKeysOn: false, mcpOn: false));

    [Theory]
    [InlineData("/auth/oauth/register", true)]
    [InlineData("/auth/oauth/register/", true)]
    [InlineData("/auth/oauth/authorize", true)]
    [InlineData("/auth/oauth/authorize/", true)]
    [InlineData("/auth/oauth/token", true)]
    [InlineData("/auth/oauth/token/", true)]
    [InlineData("/.well-known/oauth-authorization-server/auth", true)]
    [InlineData("/auth/.well-known/openid-configuration", true)]
    [InlineData("/auth/oauth/requests/abc", false)]
    [InlineData("/auth/login", false)]
    [InlineData("/auth/oauth/registers", false)]
    public void The_oauth_shape_is_for_the_oauth_paths_only(string path, bool expected) =>
        Assert.Equal(expected, RatePolicies.IsOAuthPath(new PathString(path)));

    [Fact]
    public void Register_keeps_the_index_by_value()
    {
        Assert.Equal(5, (int)RatePolicy.Register);
        Assert.Equal("register", RatePolicies.NameOf(RatePolicy.Register));
        Assert.Equal(10, RatePolicies.DefaultPermitPerMinute(RatePolicy.Register));
    }
}
