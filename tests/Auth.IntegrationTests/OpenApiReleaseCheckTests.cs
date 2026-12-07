using System.Text.Json.Nodes;

namespace Auth.IntegrationTests;

/// <summary>Spec 0022, A3 and criterion 7: the release copy of the OpenAPI document, on fixture changelogs.</summary>
public sealed class OpenApiReleaseCheckTests
{
    private static readonly JsonNode Snapshot = JsonNode.Parse("""{"openapi":"3.1.1","info":{"version":"v1"}}""")!;
    private const string Equal = """{ "info": { "version": "v1" }, "openapi": "3.1.1" }""";   // same document, other layout
    private const string Different = """{"openapi":"3.1.1","info":{"version":"v2"}}""";

    private static Func<string, string?> Site(Dictionary<string, string> files) => path => files.GetValueOrDefault(path);

    [Fact]
    public void A_release_heading_without_its_copy_fails_with_the_copy_command()
    {
        var message = OpenApiReleaseCheck.Evaluate("# Changelog\n\n## 0.7.0 - 2026-12-07\n", Site([]), Snapshot);
        Assert.NotNull(message);
        Assert.Contains("site/openapi/0.7.0.json", message);
        Assert.Contains("cp docs/api/openapi.json site/openapi/0.7.0.json", message);
    }

    [Fact]
    public void A_release_heading_with_a_different_copy_fails_naming_it()
    {
        var message = OpenApiReleaseCheck.Evaluate("## 0.7.0 - 2026-12-07\n", Site(new() { ["openapi/0.7.0.json"] = Different }), Snapshot);
        Assert.NotNull(message);
        Assert.Contains("site/openapi/0.7.0.json differs from docs/api/openapi.json", message);
    }

    [Fact]
    public void A_release_heading_with_an_equal_copy_passes() =>
        Assert.Null(OpenApiReleaseCheck.Evaluate("## 0.7.0 - 2026-12-07\n", Site(new() { ["openapi/0.7.0.json"] = Equal }), Snapshot));

    [Fact]
    public void A_later_release_is_checked_too() =>
        Assert.NotNull(OpenApiReleaseCheck.Evaluate("## 0.10.0 - 2027-03-01\n", Site([]), Snapshot));

    [Theory]
    [InlineData("## Unreleased\n\n## 0.6.0 - 2026-12-06\n")]
    [InlineData("## 0.6.0 - 2026-12-06\n")]
    [InlineData("## python-v0.3.0 - 2026-12-07\n\n## 0.7.0 - 2026-12-07\n")]
    public void Other_first_headings_pass_with_nothing_compared(string changelog) =>
        Assert.Null(OpenApiReleaseCheck.Evaluate(changelog, _ => throw new InvalidOperationException("nothing may be read"), Snapshot));
}
