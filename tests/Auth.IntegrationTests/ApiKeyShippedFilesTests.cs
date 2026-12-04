using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Auth.Server.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020: the files that ship turn API keys on and pass the verifier secret (Manifest, Configuration, Sample backend).</summary>
public sealed class ApiKeyShippedFilesTests(PostgresFixture postgres, KeyMaterialFixture keys)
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

    [Theory]
    [InlineData("deploy/auth.yaml")]
    [InlineData("samples/notes-api/auth.yaml")]
    public void The_shipped_manifests_turn_api_keys_on_with_the_default_lifetime(string relative)   // spec 0020 → Manifest
    {
        var text = File.ReadAllText(RepositoryFile(relative));
        var result = ManifestParser.Parse(text);

        Assert.Null(result.Error);
        Assert.True(result.Manifest!.ApiKeys.Enabled);
        Assert.Equal(90, result.Manifest.ApiKeys.MaxLifetimeDays);
        Assert.Contains("\n# api_keys ", text, StringComparison.Ordinal);   // a comment line in the style of the other keys
    }

    [Fact]
    public void The_development_compose_requires_the_verifier_secret_and_the_example_gives_a_valid_one()   // spec 0020 → Configuration
    {
        var compose = File.ReadAllText(RepositoryFile("deploy/docker-compose.yml"));
        var overlay = File.ReadAllText(RepositoryFile("samples/notes-api/compose.yml"));
        var example = File.ReadAllLines(RepositoryFile(".env.example"));

        Assert.Contains("Auth__ApiKeys__VerifierSecret: ${AUTH_API_KEYS_VERIFIER_SECRET:?", compose, StringComparison.Ordinal);
        Assert.Contains("Auth__ApiKeys__RefusalsPerMinute: ${AUTH_API_KEYS_REFUSALS_PER_MINUTE:-}", compose, StringComparison.Ordinal);
        Assert.Contains("AUTH_API_KEYS_VERIFIER_SECRET: ${AUTH_API_KEYS_VERIFIER_SECRET:?", overlay, StringComparison.Ordinal);
        Assert.Contains("AUTH_KEY_VERIFY_URL: http://auth:8080/auth/keys/verify", overlay, StringComparison.Ordinal);
        const string name = "AUTH_API_KEYS_VERIFIER_SECRET=";
        var line = Assert.Single(example, l => l.StartsWith(name, StringComparison.Ordinal));
        Assert.True(ApiKeyFeature.IsValidSecret(line[name.Length..]));   // a copied .env gives a healthy stack
        Assert.Equal(ApiKeyFeature.DevelopmentVerifierSecret, line[name.Length..]);   // the value the server refuses outside Development
        Assert.Contains("AUTH_API_KEYS_REFUSALS_PER_MINUTE=", example);
    }

    [Fact]
    public void The_production_compose_passes_both_variables_as_optional_and_the_example_and_the_production_test_list_them()   // spec 0020 → Configuration
    {
        var compose = File.ReadAllText(RepositoryFile("deploy/docker-compose.prod.yml"));
        var example = File.ReadAllLines(RepositoryFile("deploy/.env.prod.example"));

        Assert.Contains("Auth__ApiKeys__VerifierSecret: ${AUTH_API_KEYS_VERIFIER_SECRET:-}", compose, StringComparison.Ordinal);
        Assert.Contains("Auth__ApiKeys__RefusalsPerMinute: ${AUTH_API_KEYS_REFUSALS_PER_MINUTE:-}", compose, StringComparison.Ordinal);
        Assert.Contains("AUTH_API_KEYS_VERIFIER_SECRET=", example);   // a line of its own, blank
        Assert.Contains("AUTH_API_KEYS_REFUSALS_PER_MINUTE=", example);
        Assert.Contains(
            "AUTH_API_KEYS_VERIFIER_SECRET=$API_KEYS_VERIFIER_SECRET",
            File.ReadAllText(RepositoryFile("scripts/e2e-prod.sh")),
            StringComparison.Ordinal);   // the production test runs deploy/auth.yaml, which turns keys on, and must stay healthy
    }

    [Fact]
    public async Task A_host_with_the_notes_manifest_and_a_secret_answers_the_verification()   // spec 0020 → Sample backend
    {
        await using var factory = new AuthAppFactory(postgres, keys)
            .WithSetting(ManifestSettings.PathKey, "../../samples/notes-api/auth.yaml");
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, ApiKeyPaths.Verify);
        request.Headers.Add(ApiKeyPaths.VerifierHeader, factory.VerifierSecret);
        request.Content = System.Net.Http.Json.JsonContent.Create(new { key = ApiKeyFormat.NewKey().Key });

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.True(factory.Services.GetRequiredService<ApiKeyFeature>().Available);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"active":false}""", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void The_api_key_script_runs_on_the_stack_of_the_notes_script()   // spec 0020 → End-to-end script
    {
        var script = File.ReadAllText(RepositoryFile("scripts/e2e-api-keys.sh"));

        Assert.DoesNotContain("\r", script, StringComparison.Ordinal);
        Assert.Contains(
            "compose=(docker compose -f \"$root/deploy/docker-compose.yml\" -f \"$root/samples/notes-api/compose.yml\" -f \"$root/tests/Auth.FakeOidc/compose.yml\"",
            script,
            StringComparison.Ordinal);
        Assert.Contains("export COMPOSE_PROJECT_NAME=\"${COMPOSE_PROJECT_NAME:-auth-core-notes}\"", script, StringComparison.Ordinal);
        Assert.Contains("echo \"ALL PASS\"", script, StringComparison.Ordinal);
    }
}
