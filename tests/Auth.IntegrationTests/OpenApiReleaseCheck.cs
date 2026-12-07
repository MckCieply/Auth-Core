using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Auth.IntegrationTests;

/// <summary>Spec 0022, A3: at a server release 0.7.0 or later, site/openapi/&lt;version&gt;.json must equal docs/api/openapi.json.</summary>
public static partial class OpenApiReleaseCheck
{
    private static readonly Version First = new(0, 7, 0);

    [GeneratedRegex(@"^## (?<heading>\S+)", RegexOptions.Multiline)]
    private static partial Regex Heading();

    public static string? Evaluate(string changelogText, Func<string, string?> readSiteFile, JsonNode snapshot)
    {
        ArgumentNullException.ThrowIfNull(changelogText);
        ArgumentNullException.ThrowIfNull(readSiteFile);
        var match = Heading().Match(changelogText);
        if (!match.Success || !Version.TryParse(match.Groups["heading"].Value, out var version) || version.Build < 0 || version < First)
        {
            return null;   // ## Unreleased, ## python-v..., an older server version: nothing to compare
        }

        var name = $"{version.Major}.{version.Minor}.{version.Build}";
        var text = readSiteFile($"openapi/{name}.json");
        if (text is null)
        {
            return $"site/openapi/{name}.json is missing for the release heading ## {name}: run `cp docs/api/openapi.json site/openapi/{name}.json` and commit it with the heading.";
        }

        return JsonNode.DeepEquals(JsonNode.Parse(text), snapshot)
            ? null
            : $"site/openapi/{name}.json differs from docs/api/openapi.json: copy the snapshot again.";
    }
}
