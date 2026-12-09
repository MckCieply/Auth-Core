using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 7 (matching) and Decision 23: https exact, loopback without its port, host never interchangeable.</summary>
public sealed class RedirectUriMatchingTests
{
    [Theory]
    [InlineData("http://127.0.0.1:33418/callback", "http://127.0.0.1/callback", true)]
    [InlineData("http://127.0.0.1:50123/callback", "http://127.0.0.1/callback", true)]
    [InlineData("http://127.0.0.1/callback", "http://127.0.0.1:9000/callback", true)]
    [InlineData("http://[::1]:4000/cb", "http://[::1]/cb", true)]
    [InlineData("http://localhost:4000/cb", "http://localhost/cb", true)]
    [InlineData("http://127.0.0.1:33418/callback", "http://localhost/callback", false)]
    [InlineData("http://127.0.0.1:33418/other", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1:33418/callback?x=1", "http://127.0.0.1/callback", false)]
    [InlineData("https://agent.example/cb", "https://agent.example/cb", true)]
    [InlineData("https://agent.example:8443/cb", "https://agent.example/cb", false)]
    [InlineData("https://agent.example/cb/", "https://agent.example/cb", false)]
    [InlineData("https://Agent.example/cb", "https://agent.example/cb", false)]
    [InlineData("https://agent.example/%63b", "https://agent.example/cb", false)]
    // Hostile requested values against a loopback registration (review 1, P1-1): each must stay false.
    [InlineData("http://127.0.0.1@evil.example/callback", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1.evil.example/callback", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1:80%40evil.example/callback", "http://127.0.0.1/callback", false)]
    [InlineData("http://evil.example@127.0.0.1/callback", "http://127.0.0.1/callback", false)]
    [InlineData("http://[::1]/callback", "http://127.0.0.1/callback", false)]
    [InlineData("http://localhost.evil.example/callback", "http://localhost/callback", false)]
    [InlineData("HTTP://127.0.0.1/callback", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1:33418/CALLBACK", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1:33418/callback/", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1/callback#x", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1/callback/..", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1:33418/x/../callback", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1:33418/%2e%2e/callback", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1:99999/callback", "http://127.0.0.1/callback", false)]
    [InlineData("not a uri", "http://127.0.0.1/callback", false)]
    [InlineData("https://agent.example./cb", "https://agent.example./cb", false)]
    [InlineData("https://agent.example./cb", "https://agent.example/cb", false)]
    [InlineData("http://127.0.0.1@127.0.0.1/callback", "http://127.0.0.1/callback", false)]
    public void A_requested_uri_matches_by_the_rule(string requested, string registered, bool matches) =>
        Assert.Equal(matches, RedirectUriRule.Matches(requested, [registered]));

    [Theory]
    [InlineData("https://agent.example/cb", false, true)]
    [InlineData("http://127.0.0.1/cb", false, true)]
    [InlineData("http://[::1]:9/cb", false, true)]
    [InlineData("http://localhost/cb", false, true)]
    [InlineData("http://127.0.0.1/cb", true, false)]
    [InlineData("http://example.com/cb", false, false)]
    [InlineData("javascript:alert(1)", false, false)]
    [InlineData("myapp:/cb", false, false)]
    [InlineData("https://agent.example/cb#x", false, false)]
    [InlineData("https://u@agent.example/cb", false, false)]
    [InlineData("https:///cb", false, false)]
    [InlineData("http://[fe80::1%25eth0]/cb", false, false)]
    [InlineData("https://agent.exämple/cb", false, false)]
    [InlineData("http://127.0.0.2/cb", false, false)]
    [InlineData("HTTP://127.0.0.1/cb", false, false)]
    [InlineData("http://127.0.0.1@evil.example/cb", false, false)]
    [InlineData("http://127.0.0.1:80%40evil.example/cb", false, false)]
    [InlineData("http://127.0.0.1/cb/..", false, false)]
    [InlineData("https://agent.example/a/%2E%2E/cb", false, false)]
    [InlineData("http://LOCALHOST/cb", false, false)]
    [InlineData("https://agent.example@agent.example/cb", false, false)]
    [InlineData("https://agent.example./cb", false, false)]
    [InlineData("https://agent.example.:8443/cb", false, false)]
    [InlineData("http://localhost./cb", false, false)]
    public void A_redirect_uri_follows_the_rule(string uri, bool web, bool allowed) =>
        Assert.Equal(allowed, RedirectUriRule.IsAllowed(uri, web));

    [Fact]
    public void A_uri_of_2001_characters_is_refused() =>
        Assert.False(RedirectUriRule.IsAllowed("https://agent.example/" + new string('a', 2001 - 22), false));
}

public sealed class AuthorizeRedirectMatchingTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    // The row with %40 in the port is refused by OpenIddict's own redirect_uri syntax check (invalid_request) before Matches runs.
    // Review 1, P1-1 and P2-5: every refused row names invalid_redirect_uri, so a refusal for another reason goes red; the hostile rows
    // prove the endpoint refuses before Matches (TryParse first) and never sends the browser to the requested value.
    [Theory]
    [InlineData("http://127.0.0.1:33418/callback", null)]
    [InlineData("http://127.0.0.1:50123/callback", null)]
    [InlineData("http://localhost:33418/callback", "invalid_redirect_uri")]
    [InlineData("http://[::1]:33418/callback", "invalid_redirect_uri")]
    [InlineData("http://127.0.0.1:33418/callback?x=1", "invalid_redirect_uri")]
    [InlineData("http://127.0.0.1@evil.example/callback", "invalid_redirect_uri")]
    [InlineData("http://127.0.0.1.evil.example/callback", "invalid_redirect_uri")]
    [InlineData("http://127.0.0.1:80%40evil.example/callback", "invalid_request")]
    [InlineData("HTTP://127.0.0.1/callback", "invalid_redirect_uri")]
    [InlineData("http://127.0.0.1:33418/callback/..", "invalid_redirect_uri")]
    [InlineData("http://127.0.0.1.:33418/callback", "invalid_redirect_uri")]
    [InlineData("http://localhost.:33418/callback", "invalid_redirect_uri")]
    public async Task A_loopback_redirect_matches_on_any_port_and_nothing_else(string requested, string? error)
    {
        var client = await RegisterAsync("http://127.0.0.1/callback");

        using var response = await AuthorizeAsync(Query(client, requested));

        if (error is null)
        {
            // Task 11 ends a valid request at the hand-off; Task 12 makes it the 302 to ?request=. Here: no error diversion.
            Assert.False((response.Headers.Location?.OriginalString ?? "").StartsWith(AuthAppFactory.McpConsentUrl + "?error=", StringComparison.Ordinal));
        }
        else
        {
            Assert.Equal(error, AgentFlows.ConsentErrorOf(response));
        }
    }

    [Fact]
    public async Task An_https_redirect_matches_exactly_only()
    {
        var client = await RegisterAsync("https://agent.example/cb", "web");

        using var exact = await AuthorizeAsync(Query(client, "https://agent.example/cb"));
        using var withPort = await AuthorizeAsync(Query(client, "https://agent.example:443/cb"));

        using var withSlash = await AuthorizeAsync(Query(client, "https://agent.example/cb/"));
        using var upperHost = await AuthorizeAsync(Query(client, "https://Agent.example/cb"));
        using var trailingDot = await AuthorizeAsync(Query(client, "https://agent.example./cb"));

        Assert.False((exact.Headers.Location?.OriginalString ?? "").Contains("?error=", StringComparison.Ordinal));
        Assert.Equal("invalid_redirect_uri", AgentFlows.ConsentErrorOf(withPort));
        Assert.Equal("invalid_redirect_uri", AgentFlows.ConsentErrorOf(withSlash));
        Assert.Equal("invalid_redirect_uri", AgentFlows.ConsentErrorOf(upperHost));
        Assert.Equal("invalid_redirect_uri", AgentFlows.ConsentErrorOf(trailingDot));
    }
}
