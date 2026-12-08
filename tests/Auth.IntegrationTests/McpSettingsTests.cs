using Auth.Server.Agents;
using Microsoft.Extensions.Configuration;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023 → Configuration, the resource rules of <see cref="McpSettings.Load"/> on their own (minor batch, Tasks 2).</summary>
public sealed class McpSettingsTests
{
    private const string Issuer = "https://auth.example.com/auth";

    private static McpSettings Load(string resource, string audience = "auth-core-dev")
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [McpSettings.ConsentUrlKey] = "https://auth.example.com/connect-agent",
            [McpSettings.ResourcesKey + ":0"] = resource,
        }).Build();
        return McpSettings.Load(configuration, isDevelopment: false, Issuer, audience);
    }

    [Theory]
    [InlineData("https://auth.example.com/auth")]
    [InlineData("https://auth.example.com")]
    public void The_issuer_and_a_path_prefix_of_it_are_refused(string resource)
    {
        var settings = Load(resource);

        Assert.Equal(McpSettings.ResourcesKey, settings.ProblemKey);
        Assert.Contains("prefix of the issuer", settings.ProblemRule, StringComparison.Ordinal);
    }

    // Review of Task 2, Minor 1: the prefix is on a path boundary, so a resource that only shares leading characters is a different URI.
    [Theory]
    [InlineData("https://auth.example.co")]
    [InlineData("https://auth.example.com/au")]
    public void A_resource_that_shares_only_leading_characters_with_the_issuer_is_accepted(string resource)
    {
        var settings = Load(resource);

        Assert.True(settings.Complete, settings.ProblemRule);
        Assert.Equal([resource], settings.Resources);
    }

    // Review of Task 2, Minor 4: an audience is not a URI in a real host, so the equality branch needs its own caller.
    [Fact]
    public void A_resource_equal_to_the_audience_is_refused()
    {
        var settings = Load("https://notes.example.com/mcp", audience: "https://notes.example.com/mcp");

        Assert.Equal(McpSettings.ResourcesKey, settings.ProblemKey);
        Assert.Contains("must not equal Auth:Tokens:Audience", settings.ProblemRule, StringComparison.Ordinal);
    }

    [Fact]
    public void A_resource_that_differs_from_the_audience_is_accepted()
    {
        Assert.True(Load("https://notes.example.com/mcp", audience: "https://notes.example.com/other").Complete);
    }
}
