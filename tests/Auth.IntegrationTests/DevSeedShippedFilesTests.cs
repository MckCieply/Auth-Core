using System.Text.Json;
using System.Text.Json.Nodes;

namespace Auth.IntegrationTests;

/// <summary>G5 (spec 0022, criterion 21): the opt-in lives in the dev compose only; no shipped production file names the seed.</summary>
public sealed class DevSeedShippedFilesTests
{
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

    /// <summary>Every property named DevSeed, at any depth, with its path.</summary>
    private static IEnumerable<(string Path, JsonObject Seed)> SeedSections(JsonNode? node, string path)
    {
        if (node is not JsonObject obj)
        {
            yield break;
        }

        foreach (var (name, child) in obj)
        {
            if (string.Equals(name, "DevSeed", StringComparison.OrdinalIgnoreCase) && child is JsonObject seed)
            {
                yield return (path + name, seed);
            }

            foreach (var found in SeedSections(child, path + name + ":"))
            {
                yield return found;
            }
        }
    }

    [Fact]
    public void No_appsettings_file_holds_a_seed_key_but_SecondOrgName()
    {
        // Only src/Auth.Server itself, never the copies in bin/ or obj/.
        var files = Directory.GetFiles(RepositoryFile("src/Auth.Server"), "appsettings*.json", SearchOption.TopDirectoryOnly);
        Assert.Contains(files, f => Path.GetFileName(f) == "appsettings.Development.json");
        var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("DevSeed:", text, StringComparison.OrdinalIgnoreCase);   // no flat "Auth:DevSeed:X" key either
            foreach (var (path, seed) in SeedSections(JsonNode.Parse(text, documentOptions: options), ""))
            {
                Assert.Equal("Auth:DevSeed", path, ignoreCase: true);
                Assert.All(seed, pair => Assert.Equal("SecondOrgName", pair.Key, ignoreCase: true));
            }
        }
    }

    [Fact]
    public void The_image_sets_no_environment_and_no_seed_key()
    {
        var dockerfile = File.ReadAllText(RepositoryFile("src/Auth.Server/Dockerfile"));
        Assert.DoesNotContain("DevSeed", dockerfile, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ASPNETCORE_ENVIRONMENT", dockerfile, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("deploy/docker-compose.prod.yml")]
    [InlineData("deploy/.env.prod.example")]
    [InlineData("scripts/prod-test.compose.yml")]
    [InlineData("deploy/auth.yaml")]
    [InlineData("samples/notes-api/auth.yaml")]
    [InlineData("samples/notes-api/compose.yml")]
    [InlineData("samples/notes-web/compose.yml")]
    [InlineData("tests/Auth.FakeOidc/compose.yml")]
    public void A_production_file_names_no_seed_key(string relative)
    {
        var text = File.ReadAllText(RepositoryFile(relative));
        Assert.DoesNotContain("DevSeed", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DEV_SEED", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_dev_compose_sets_the_opt_in_next_to_Development()
    {
        var lines = File.ReadAllLines(RepositoryFile("deploy/docker-compose.yml"));
        var start = Array.FindIndex(lines, l => l == "  auth:");
        Assert.True(start >= 0, "deploy/docker-compose.yml has no service auth");
        // The service ends at the next line indented by exactly two spaces (the next service) or at the end of the file.
        var end = Array.FindIndex(lines, start + 1, l => l.Length > 2 && l.StartsWith("  ", StringComparison.Ordinal) && l[2] != ' ' && l[2] != '#');
        var block = lines[start..(end < 0 ? lines.Length : end)].Select(l => l.Trim()).ToList();

        Assert.Contains("ASPNETCORE_ENVIRONMENT: Development", block);
        Assert.Contains("Auth__DevSeed__Enabled: \"true\"", block);
        Assert.Single(lines, l => l.Contains("Auth__DevSeed__Enabled", StringComparison.Ordinal));
        Assert.Contains("Auth__DevSeed__MemberEmail: ${AUTH_DEV_SEED_MEMBER_EMAIL:-}", block);
        Assert.Contains("Auth__DevSeed__MemberPassword: ${AUTH_DEV_SEED_MEMBER_PASSWORD:-}", block);
    }

    [Fact]
    public void The_example_env_has_the_member_lines()
    {
        var example = File.ReadAllLines(RepositoryFile(".env.example"));
        Assert.Contains("AUTH_DEV_SEED_MEMBER_EMAIL=member@example.com", example);
        Assert.Contains("AUTH_DEV_SEED_MEMBER_PASSWORD=Dev-Member-Passw0rd", example);
    }
}
