using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Auth.Server.Tokens;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0022, A3 and criterion 6, amended by spec 0023 A13: docs/api/openapi.json is the document a Production host serves with
/// deploy/auth.yaml plus <c>mcp: enabled: true</c> and the two agent settings, so it lists the agent endpoints. With
/// AUTH_CORE_OPENAPI_WRITE=1 the test rewrites the file and fails, so write mode never passes silently.
/// </summary>
public sealed class OpenApiSnapshotTests(PostgresFixture postgres, KeyMaterialFixture keys)
{
    private const string WriteVariable = "AUTH_CORE_OPENAPI_WRITE";

    // A Production host takes https only: the issuer, the consent address and the resource of the agent settings share one https origin.
    private const string ProductionOrigin = "https://auth.example.test";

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

    private static AuthAppFactory ConfigureAgents(AuthAppFactory factory)
    {
        File.AppendAllText(factory.ManifestPath, AuthAppFactory.McpBlock());
        return factory.WithSetting(TokenOptions.IssuerKey, ProductionOrigin + "/auth")
            .WithSetting(McpSettings.ResourcesKey + ":0", ProductionOrigin + "/mcp")
            .WithSetting(McpSettings.ConsentUrlKey, ProductionOrigin + "/connect-agent");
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
        await using var factory = ConfigureAgents(new AuthAppFactory(postgres, keys)
            .WithEnvironment("Production")
            .WithManifest(File.ReadAllText(RepositoryFile("deploy/auth.yaml"))));   // the test's own copy of the manifest gets the block; deploy/auth.yaml does not change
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

    public static TheoryData<string, string> AgentOperations => new()
    {
        { "/auth/oauth/requests/{handle}", "get" },
        { "/auth/oauth/requests/{handle}/approve", "post" },
        { "/auth/oauth/requests/{handle}/deny", "post" },
        { "/auth/account/agents", "get" },
        { "/auth/account/agents/{id}", "delete" },
        { "/auth/org/agents", "get" },
        { "/auth/org/agents/{id}", "delete" },
        { "/auth/oauth/register", "post" },
    };

    [Theory]
    [MemberData(nameof(AgentOperations))]
    public void The_snapshot_lists_each_agent_operation_and_says_it_needs_the_feature(string path, string method)
    {
        var snapshot = JsonNode.Parse(File.ReadAllText(RepositoryFile("docs/api/openapi.json")))!;

        var operation = snapshot["paths"]![path]?[method];

        Assert.NotNull(operation);
        Assert.Contains("mcp.enabled", operation["description"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_the_feature_off_the_document_has_no_agent_operation()
    {
        await using var factory = new AuthAppFactory(postgres, keys)
            .WithEnvironment("Production")
            .WithManifest(File.ReadAllText(RepositoryFile("deploy/auth.yaml")));
        using var client = factory.CreateClient();
        var served = JsonNode.Parse(await client.GetStringAsync("/auth/openapi/v1.json", TestContext.Current.CancellationToken))!;

        var paths = served["paths"]!.AsObject().Select(p => p.Key).ToList();
        Assert.DoesNotContain(paths, p => p.StartsWith("/auth/oauth/", StringComparison.Ordinal) || p.Contains("/agents", StringComparison.Ordinal));
        Assert.DoesNotContain("\"Agents\"", served.ToJsonString(), StringComparison.Ordinal);
        // The rest of the equality with the feature off (the host with the block off equals the host without it) is McpFeatureOffTests'.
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
