using Auth.Server.Agents;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023 → Configuration: the rules of a configured resource and the normalization of a requested one.</summary>
public sealed class ResourceUrisTests
{
    [Theory]
    [InlineData("https://notes.example.com/mcp", false, true)]
    [InlineData("https://notes.example.com", false, true)]
    [InlineData("https://notes.example.com:8443/mcp", false, true)]
    [InlineData("http://localhost:8080/mcp", true, true)]
    [InlineData("http://127.0.0.1:8080/mcp", true, true)]
    [InlineData("http://localhost:8080/mcp", false, false)]
    [InlineData("http://notes.example.com/mcp", true, false)]
    [InlineData("https://Notes.example.com/mcp", false, false)]
    [InlineData("https://notes.example.com:443/mcp", false, false)]
    [InlineData("https://notes.example.com/mcp/", false, false)]
    [InlineData("https://notes.example.com/", false, false)]
    [InlineData("https://notes.example.com/mcp?x=1", false, false)]
    [InlineData("https://notes.example.com/mcp#x", false, false)]
    [InlineData("https://user@notes.example.com/mcp", false, false)]
    [InlineData("https://notes.example.com:/mcp", false, false)]
    [InlineData("mcp", false, false)]
    [InlineData("", false, false)]
    public void A_configured_resource_follows_the_rules(string value, bool development, bool accepted) =>
        Assert.Equal(accepted, ResourceUris.IsConfigurable(value, development));

    [Theory]
    [InlineData("HTTP://LOCALHOST:8080/mcp", "http://localhost:8080/mcp")]
    [InlineData("https://NOTES.example.com:443/mcp", "https://notes.example.com/mcp")]
    [InlineData("http://localhost:80/mcp", "http://localhost/mcp")]
    [InlineData("https://notes.example.com/", "https://notes.example.com")]
    [InlineData("https://notes.example.com/MCP", "https://notes.example.com/MCP")]
    [InlineData("https://notes.example.com/mcp/", "https://notes.example.com/mcp/")]
    [InlineData("https://notes.example.com/a/../mcp", "https://notes.example.com/a/../mcp")]
    [InlineData("https://notes.example.com/%6Dcp", "https://notes.example.com/%6Dcp")]
    public void A_requested_resource_is_normalized_only_in_scheme_host_port_and_root(string requested, string normalized) =>
        Assert.Equal(normalized, ResourceUris.Normalize(requested));

    [Theory]
    [InlineData("https://notes.example.com/mcp?x=1")]
    [InlineData("https://notes.example.com/mcp#x")]
    [InlineData("https://u:p@notes.example.com/mcp")]
    [InlineData("notes.example.com/mcp")]
    [InlineData("https://notes.example.com:/mcp")]
    [InlineData("https://notes.example.com:")]
    [InlineData("")]
    public void A_requested_resource_with_a_query_fragment_or_user_info_is_refused(string requested) =>
        Assert.Null(ResourceUris.Normalize(requested));

    [Fact]
    public void Match_answers_the_configured_form()
    {
        string[] configured = ["http://localhost:8080/mcp", "http://localhost:8080/mcp-b"];

        Assert.Equal("http://localhost:8080/mcp", ResourceUris.Match("HTTP://LOCALHOST:8080/mcp", configured));
        Assert.Null(ResourceUris.Match("http://localhost:8080/mcp/", configured));
        Assert.Null(ResourceUris.Match(null, configured));
    }
}
