using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → Configuration: the verifier secret and the health check <c>api_keys</c> (criterion 2).</summary>
public sealed class ApiKeyFeatureTests(PostgresFixture postgres, KeyMaterialFixture keys)
{
    private static string Distinct(int length) =>
        new([.. Enumerable.Range(0, length).Select(i => "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/="[i % 65])]);

    public static TheoryData<string?> WeakSecrets() => new()
    {
        (string?)null,
        "",
        "   ",
        Distinct(31),
        new string('a', 16) + new string('b', 16),                       // 32 characters, 2 distinct
        string.Concat(Enumerable.Repeat("ABCDEFGHIJKLMNO", 3)),          // 45 characters, 15 distinct
        Distinct(20) + " " + Distinct(20),                               // a space
        Distinct(20) + (char)0x09 + Distinct(20),                        // a tab
        Distinct(20) + (char)0xE9 + Distinct(20),                        // not ASCII
    };

    [Theory]
    [MemberData(nameof(WeakSecrets))]
    public void A_short_repetitive_or_unprintable_secret_is_not_valid(string? secret)
    {
        Assert.False(ApiKeyFeature.IsValidSecret(secret));
    }

    [Fact]
    public void Thirty_two_printable_characters_with_sixteen_distinct_are_valid()
    {
        Assert.True(ApiKeyFeature.IsValidSecret(Distinct(32)));
        Assert.True(ApiKeyFeature.IsValidSecret(string.Concat(Enumerable.Repeat("ABCDEFGHIJKLMNOP", 2))));
    }

    [Theory]
    [MemberData(nameof(WeakSecrets))]
    public async Task Keys_on_without_a_valid_secret_degrade_health_and_login_still_works(string? secret)
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new AuthAppFactory(postgres, keys)
            .WithManifest(AuthAppFactory.ApiKeysManifest)
            .WithSetting(ApiKeySettings.VerifierSecretKey, secret)
            .WithServices(services => services.AddSingleton<ILoggerProvider>(logs));
        using var client = factory.CreateClient();

        Assert.Equal("Degraded", await client.GetStringAsync("/auth/health", TestContext.Current.CancellationToken));
        Assert.False(factory.Services.GetRequiredService<ApiKeyFeature>().Available);
        Assert.NotEmpty(await LoginApi.LoginToken(client, factory));
        var warning = Assert.Single(logs.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains(ApiKeySettings.VerifierSecretKey, StringComparison.Ordinal));
        if (!string.IsNullOrWhiteSpace(secret))
        {
            Assert.DoesNotContain(secret.Trim(), warning.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Keys_on_with_a_valid_secret_are_healthy()
    {
        await using var factory = new AuthAppFactory(postgres, keys).WithApiKeys();
        using var client = factory.CreateClient();

        Assert.Equal("Healthy", await client.GetStringAsync("/auth/health", TestContext.Current.CancellationToken));
        var feature = factory.Services.GetRequiredService<ApiKeyFeature>();
        Assert.True(feature.Enabled);
        Assert.True(feature.Available);
        Assert.True(feature.VerifierMatches(factory.VerifierSecret));
        Assert.False(feature.VerifierMatches(factory.VerifierSecret + "x"));
        Assert.False(feature.VerifierMatches(new Microsoft.Extensions.Primitives.StringValues([factory.VerifierSecret, factory.VerifierSecret])));
        Assert.False(feature.VerifierMatches(Microsoft.Extensions.Primitives.StringValues.Empty));
    }

    [Fact]
    public async Task Outside_Development_the_published_development_secret_is_refused_like_a_blank_one()
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new AuthAppFactory(postgres, keys)
            .WithEnvironment("Production")
            .WithManifest(AuthAppFactory.ApiKeysManifest)
            .WithSetting(ApiKeySettings.VerifierSecretKey, ApiKeyFeature.DevelopmentVerifierSecret)
            .WithServices(services => services.AddSingleton<ILoggerProvider>(logs));
        using var client = factory.CreateClient();

        Assert.Equal("Degraded", await client.GetStringAsync("/auth/health", TestContext.Current.CancellationToken));
        var feature = factory.Services.GetRequiredService<ApiKeyFeature>();
        Assert.False(feature.Available);
        Assert.False(feature.VerifierMatches(ApiKeyFeature.DevelopmentVerifierSecret));
        var warning = Assert.Single(logs.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains(ApiKeySettings.VerifierSecretKey, StringComparison.Ordinal));
        Assert.DoesNotContain(ApiKeyFeature.DevelopmentVerifierSecret, warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_Development_the_published_development_secret_works()
    {
        await using var factory = new AuthAppFactory(postgres, keys)
            .WithEnvironment("Development")
            .WithManifest(AuthAppFactory.ApiKeysManifest)
            .WithSetting(ApiKeySettings.VerifierSecretKey, ApiKeyFeature.DevelopmentVerifierSecret);
        using var client = factory.CreateClient();

        Assert.Equal("Healthy", await client.GetStringAsync("/auth/health", TestContext.Current.CancellationToken));
        var feature = factory.Services.GetRequiredService<ApiKeyFeature>();
        Assert.True(feature.Available);
        Assert.True(feature.VerifierMatches(ApiKeyFeature.DevelopmentVerifierSecret));
    }

    [Fact]
    public async Task Keys_off_ignore_the_secret_and_stay_healthy()
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new AuthAppFactory(postgres, keys)
            .WithSetting(ApiKeySettings.VerifierSecretKey, "short")
            .WithServices(services => services.AddSingleton<ILoggerProvider>(logs));
        using var client = factory.CreateClient();

        Assert.Equal("Healthy", await client.GetStringAsync("/auth/health", TestContext.Current.CancellationToken));
        var feature = factory.Services.GetRequiredService<ApiKeyFeature>();
        Assert.False(feature.Enabled);
        Assert.False(feature.Available);
        Assert.DoesNotContain(logs.Entries, e => e.Message.Contains(ApiKeySettings.VerifierSecretKey, StringComparison.Ordinal));
    }
}
