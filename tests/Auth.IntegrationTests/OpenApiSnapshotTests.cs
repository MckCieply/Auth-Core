using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Auth.IntegrationTests.Infrastructure;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0022, A3 and criterion 6: docs/api/openapi.json is the document a Production host serves with deploy/auth.yaml. With
/// AUTH_CORE_OPENAPI_WRITE=1 the test rewrites the file and fails, so write mode never passes silently.
/// </summary>
public sealed class OpenApiSnapshotTests(PostgresFixture postgres, KeyMaterialFixture keys)
{
    private const string WriteVariable = "AUTH_CORE_OPENAPI_WRITE";

    private static string RepositoryFile(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Auth-Core.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, relative);
    }

    /// <summary>Two-space indentation, \n line ends whatever the operating system, a final newline.</summary>
    internal static string Serialize(JsonNode document)
    {
        var options = new JsonWriterOptions { Indented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, options))
        {
            document.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    [Fact]
    public async Task The_served_document_equals_the_snapshot()
    {
        await using var factory = new AuthAppFactory(postgres, keys)
            .WithEnvironment("Production")
            .WithManifest(File.ReadAllText(RepositoryFile("deploy/auth.yaml")));
        using var client = factory.CreateClient();
        var served = JsonNode.Parse(await client.GetStringAsync("/auth/openapi/v1.json", TestContext.Current.CancellationToken))!;
        var path = RepositoryFile("docs/api/openapi.json");

        if (Environment.GetEnvironmentVariable(WriteVariable) == "1")
        {
            await File.WriteAllTextAsync(path, Serialize(served), new UTF8Encoding(false), TestContext.Current.CancellationToken);
            Assert.Fail("the snapshot was rewritten: review and commit it");
        }

        Assert.True(File.Exists(path), "docs/api/openapi.json is missing: run scripts/openapi-snapshot.sh");
        var snapshot = JsonNode.Parse(await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken))!;
        Assert.True(JsonNode.DeepEquals(served, snapshot), "the served document differs from docs/api/openapi.json: run scripts/openapi-snapshot.sh, review and commit");
    }

    [Fact]
    public void The_real_changelog_passes_the_release_check()   // the release-day check of criterion 7
    {
        var snapshot = JsonNode.Parse(File.ReadAllText(RepositoryFile("docs/api/openapi.json")))!;
        var changelog = File.ReadAllText(RepositoryFile("CHANGELOG.md"));
        string? ReadSite(string relative)
        {
            var file = RepositoryFile(Path.Combine("site", relative));
            return File.Exists(file) ? File.ReadAllText(file) : null;
        }

        Assert.Null(OpenApiReleaseCheck.Evaluate(changelog, ReadSite, snapshot));
    }
}
