using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0023, criterion 4 (the inputs; Task 4 adds that the paths then answer as unmapped). Plan 0023, M1: the public health body is the
/// plain "Degraded"; the entry "mcp" and its description are read from HealthCheckService in the test host.
/// </summary>
public sealed class McpConfigTests(PostgresFixture postgres, KeyMaterialFixture keys) : MailTestBase(postgres, keys)
{
    private const string ProductionIssuer = "https://auth.example.com/auth";
    private const string ProductionConsentUrl = "https://auth.example.com/connect-agent";

    /// <summary>
    /// The warning lines the host wrote (<see cref="CapturingLoggerProvider.Entries"/> has no warning filter of its own). The health service
    /// logs a Degraded entry's description at Warning too, so a test that counts the start warning matches its first words.
    /// </summary>
    private IEnumerable<string> Warnings => Logs.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message);

    public static TheoryData<string, string?, string> Broken => new()
    {
        { McpSettings.ConsentUrlKey, "", McpSettings.ConsentUrlKey },
        { McpSettings.ConsentUrlKey, "https://other.example.com/connect-agent", McpSettings.ConsentUrlKey },
        { McpSettings.ConsentUrlKey, "http://localhost:8080/connect-agent#x", McpSettings.ConsentUrlKey },
        { McpSettings.ResourcesKey + ":0", "", McpSettings.ResourcesKey },
        { McpSettings.ResourcesKey + ":0", "auth-core-dev", McpSettings.ResourcesKey },
        { McpSettings.ResourcesKey + ":0", "http://localhost:8080/auth", McpSettings.ResourcesKey },
        { McpSettings.ResourcesKey + ":0", "http://localhost:8080", McpSettings.ResourcesKey },
        { McpSettings.ResourcesKey + ":0", "http://localhost:8080/mcp/", McpSettings.ResourcesKey },
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public async Task A_broken_key_turns_the_feature_off_and_health_names_it(string key, string? value, string named)
    {
        Factory.WithMcp().WithSetting(key, value);

        using var health = await Client.GetAsync("/auth/health", TestContext.Current.CancellationToken);
        var feature = Factory.Services.GetRequiredService<McpFeature>();
        var report = await Factory.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken);

        Assert.False(feature.Enabled);
        Assert.True(feature.Requested);
        Assert.Equal("Degraded", await health.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(HealthStatus.Degraded, report.Entries["mcp"].Status);
        Assert.Contains(named, report.Entries["mcp"].Description, StringComparison.Ordinal);
        Assert.Single(Warnings, line => line.StartsWith($"MCP authorization is on in the manifest, but {named} ", StringComparison.Ordinal));
    }

    // Review 1, P1-4: every key is valid for Production except the http resource, so only the environment rule can turn the feature off;
    // the next test is the same host with an https resource and proves the rest of the configuration is accepted there.
    [Fact]
    public async Task An_http_resource_outside_development_turns_the_feature_off()
    {
        Factory.WithMcp().WithEnvironment("Production")
            .WithSetting("Auth:Tokens:Issuer", ProductionIssuer)
            .WithSetting(McpSettings.ConsentUrlKey, ProductionConsentUrl);

        using var health = await Client.GetAsync("/auth/health", TestContext.Current.CancellationToken);
        var report = await Factory.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken);

        Assert.False(Factory.Services.GetRequiredService<McpFeature>().Enabled);
        Assert.Equal("Degraded", await health.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Contains(McpSettings.ResourcesKey + " must hold absolute https URIs in normalized form", report.Entries["mcp"].Description,
            StringComparison.Ordinal);
        Assert.Single(Warnings, line => line.StartsWith($"MCP authorization is on in the manifest, but {McpSettings.ResourcesKey} ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_https_resource_outside_development_keeps_the_feature_on()
    {
        Factory.WithMcp().WithEnvironment("Production")
            .WithSetting("Auth:Tokens:Issuer", ProductionIssuer)
            .WithSetting(McpSettings.ConsentUrlKey, ProductionConsentUrl)
            .WithSetting(McpSettings.ResourcesKey + ":0", "https://notes.example.com/mcp");

        using var health = await Client.GetAsync("/auth/health", TestContext.Current.CancellationToken);

        Assert.True(Factory.Services.GetRequiredService<McpFeature>().Enabled);
        Assert.Equal("Healthy", await health.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Eleven_resources_are_too_many()
    {
        Factory.WithMcp();
        for (var i = 1; i <= 10; i++)
        {
            Factory.WithSetting($"{McpSettings.ResourcesKey}:{i}", $"http://localhost:8080/mcp-{i}");
        }

        using var health = await Client.GetAsync("/auth/health", TestContext.Current.CancellationToken);
        var report = await Factory.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken);

        Assert.False(Factory.Services.GetRequiredService<McpFeature>().Enabled);
        Assert.Contains(McpSettings.ResourcesKey, report.Entries["mcp"].Description, StringComparison.Ordinal);
        Assert.Contains("1 to 10 URIs", report.Entries["mcp"].Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_equal_resources_are_refused()
    {
        Factory.WithMcp().WithSetting(McpSettings.ResourcesKey + ":1", AuthAppFactory.McpResource);

        using var health = await Client.GetAsync("/auth/health", TestContext.Current.CancellationToken);
        var report = await Factory.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken);

        Assert.False(Factory.Services.GetRequiredService<McpFeature>().Enabled);
        Assert.Contains(McpSettings.ResourcesKey, report.Entries["mcp"].Description, StringComparison.Ordinal);
        Assert.Contains("twice", report.Entries["mcp"].Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_complete_configuration_turns_the_feature_on_and_health_stays_healthy()
    {
        Factory.WithMcp();

        using var health = await Client.GetAsync("/auth/health", TestContext.Current.CancellationToken);
        var report = await Factory.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(TestContext.Current.CancellationToken);

        Assert.True(Factory.Services.GetRequiredService<McpFeature>().Enabled);
        Assert.Equal("Healthy", await health.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(HealthStatus.Healthy, report.Entries["mcp"].Status);
        // Review 1, P1-3: the positive control. The same host logged the "on" line, so the capture works and the absence below is real.
        Assert.Contains(Logs.Entries, e => e.Level == LogLevel.Information && e.Message.StartsWith("MCP authorization is on for 1 resource", StringComparison.Ordinal));
        Assert.DoesNotContain(Warnings, line => line.Contains("MCP", StringComparison.Ordinal));
    }

    [Fact]
    public async Task With_the_feature_off_the_keys_are_not_read()
    {
        Factory.WithSetting(McpSettings.ConsentUrlKey, "not a url").WithSetting(McpSettings.ResourcesKey + ":0", "ftp://x");

        using var health = await Client.GetAsync("/auth/health", TestContext.Current.CancellationToken);

        Assert.False(Factory.Services.GetRequiredService<McpFeature>().Requested);
        Assert.Equal("Healthy", await health.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.DoesNotContain(Warnings, line => line.Contains(McpSettings.ConsentUrlKey, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_broken_key_leaves_every_path_unmapped()
    {
        Factory.WithMcp().WithSetting(McpSettings.ConsentUrlKey, "");

        foreach (var (path, unmapped) in McpHost.OffPaths)
        {
            using var expected = await Client.GetAsync(unmapped);
            using var actual = await Client.GetAsync(path);

            Assert.Equal(await McpHost.FingerprintAsync(expected), await McpHost.FingerprintAsync(actual));
        }
    }
}
