using System.Net;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Seeding;
using Auth.Server.Tokens;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Auth.IntegrationTests;

/// <summary>The development seed's guards G1 to G4 (spec 0022, C2; criteria 16 to 20): a seed value outside Development stops the start.</summary>
public sealed class DevSeedGuardTests(PostgresFixture postgres, KeyMaterialFixture keys)
{
    private const string OnlyInDevelopment = "is for the Development environment only: remove it.";
    private const string IssuerRefusal =
        "The development seed runs only with a local issuer: 'Auth:DevSeed:Enabled' is true and 'Auth:Tokens:Issuer' is not local.";

    private static string UniqueDatabase() => "auth_" + Guid.NewGuid().ToString("N");

    // ToString() holds the inner exceptions too: the host wraps what Program.cs throws.
    private static string StartFails(AuthAppFactory host) => Assert.ThrowsAny<Exception>(() => host.CreateClient()).ToString();

    private static async Task<(int Users, int Companies, int Audit)> CountsAsync(AuthAppFactory host)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var ct = TestContext.Current.CancellationToken;
        return (await db.Users.CountAsync(ct), await db.Companies.CountAsync(ct), await db.AuditEvents.CountAsync(ct));
    }

    private async Task AssertRefusesTheOptInAsync(string environment)
    {
        var database = UniqueDatabase();
        await using var dev = new AuthAppFactory(postgres, keys, database);   // migrates and seeds the database first
        _ = dev.CreateClient();
        var before = await CountsAsync(dev);

        await using var host = new AuthAppFactory(postgres, keys, database)
            .WithEnvironment(environment)
            .WithSetting(DevSeedSettings.EnabledKey, "true")
            .WithSetting(DevUserSeeder.EmailKey, "seed-" + environment.ToLowerInvariant() + "@example.com")
            .WithSetting(DevUserSeeder.PasswordKey, "Correct-Horse-Battery-1");

        Assert.Contains("'Auth:DevSeed:Enabled' " + OnlyInDevelopment, StartFails(host), StringComparison.Ordinal);
        Assert.Equal(before, await CountsAsync(dev));   // no user, company or audit row written
    }

    [Fact]
    public Task Production_host_refuses_the_seed_opt_in() => AssertRefusesTheOptInAsync("Production");

    [Fact]
    public Task Staging_host_refuses_the_seed_opt_in() => AssertRefusesTheOptInAsync("Staging");

    [Fact]
    public async Task Production_host_refuses_the_seed_opt_in_before_key_material_is_read()
    {
        await using var host = new AuthAppFactory(postgres, keys)
            .WithEnvironment("Production")
            .WithoutSetting("Auth:Keys:SigningCertificatePath")
            .WithoutSetting("Auth:Keys:SigningKeyPath")
            .WithoutSetting("Auth:Keys:EncryptionCertificatePath")
            .WithoutSetting("Auth:Keys:EncryptionKeyPath")
            .WithoutSetting("ConnectionStrings:Auth")
            .WithoutSetting(TokenOptions.IssuerKey)
            .WithSetting(DevSeedSettings.EnabledKey, "true");

        var text = StartFails(host);
        Assert.Contains("'Auth:DevSeed:Enabled' " + OnlyInDevelopment, text, StringComparison.Ordinal);
        Assert.DoesNotContain("Auth:Keys:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("'Auth:Tokens:Issuer'", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Auth:DevSeed:Password", "Prod-Secret-Passw0rd-1")]
    [InlineData("Auth:DevSeed:MemberPassword", "Prod-Secret-Passw0rd-2")]
    [InlineData("Auth:DevSeed:SecondOrgName", "Prod-Secret-Company-3")]
    public async Task Production_host_refuses_a_seed_value_and_never_shows_it(string key, string value)
    {
        var logs = new CapturingLoggerProvider();
        await using var host = new AuthAppFactory(postgres, keys)
            .WithEnvironment("Production")
            .WithSetting(key, value)
            .WithServices(services => services.AddSingleton<ILoggerProvider>(logs));

        var text = StartFails(host);
        Assert.Contains($"'{key}' {OnlyInDevelopment}", text, StringComparison.Ordinal);
        Assert.DoesNotContain(value, text, StringComparison.Ordinal);
        Assert.DoesNotContain(value, logs.Text, StringComparison.Ordinal);   // kept although the guard throws before Build()
    }

    [Fact]
    // Review Focus 2: configuration keys ignore case. The env-var spelling Auth__DevSeed__X reaches the same configuration path as
    // Auth:DevSeed:X, so this test stands for it too.
    public async Task A_lower_case_key_is_still_refused()
    {
        await using var host = new AuthAppFactory(postgres, keys)
            .WithEnvironment("Production")
            .WithSetting("Auth:DevSeed:secondorgname", "Prod-Secret-Company-4");

        var text = StartFails(host);
        Assert.Contains("'Auth:DevSeed:SecondOrgName' " + OnlyInDevelopment, text, StringComparison.Ordinal);
        Assert.DoesNotContain("Prod-Secret-Company-4", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Whitespace_counts_as_blank_outside_development()   // Review Focus 1
    {
        await using var host = new AuthAppFactory(postgres, keys)
            .WithEnvironment("Production")
            .WithSetting(DevUserSeeder.PasswordKey, "   ");

        using var client = host.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/auth/health", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Enabled_yes_refuses_the_start_in_development()
    {
        await using var host = new AuthAppFactory(postgres, keys).WithSetting(DevSeedSettings.EnabledKey, "yes");

        var text = StartFails(host);
        Assert.Contains("'Auth:DevSeed:Enabled' must be 'true' or 'false'", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("TRUE")]
    [InlineData("False")]
    public async Task Enabled_takes_true_and_false_in_any_case(string value)
    {
        await using var host = new AuthAppFactory(postgres, keys).WithSetting(DevSeedSettings.EnabledKey, value);

        using var client = host.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/auth/health", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Theory]
    [InlineData("https://auth.example.com/auth", false)]
    [InlineData("http://10.0.0.5/auth", false)]
    [InlineData("http://localhost:8088/auth", true)]
    [InlineData("http://127.0.0.1:8080/auth", true)]
    [InlineData("http://[::1]:8080/auth", true)]
    [InlineData("http://auth.localhost/auth", true)]
    [InlineData(null, true)]   // unset: TokenOptions' default, http://localhost:8080/auth
    public async Task The_seed_needs_a_local_issuer(string? issuer, bool starts)
    {
        var host = new AuthAppFactory(postgres, keys);
        host = issuer is null ? host.WithoutSetting(TokenOptions.IssuerKey) : host.WithSetting(TokenOptions.IssuerKey, issuer);
        await using var _ = host;

        if (starts)
        {
            using var client = host.CreateClient();
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/auth/health", TestContext.Current.CancellationToken)).StatusCode);
        }
        else
        {
            Assert.Contains(IssuerRefusal, StartFails(host), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Development_host_without_the_opt_in_seeds_nothing_and_warns_once()   // criterion 16, second half
    {
        var logs = new CapturingLoggerProvider();
        await using var host = new AuthAppFactory(postgres, keys, UniqueDatabase())
            .WithoutSetting(DevSeedSettings.EnabledKey)   // Email and Password stay set by the factory
            .WithServices(services => services.AddSingleton<ILoggerProvider>(logs));
        _ = host.CreateClient();

        var (users, companies, _) = await CountsAsync(host);
        Assert.Equal(0, users);
        Assert.Equal(0, companies);
        Assert.Single(logs.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("'Auth:DevSeed:Enabled'", StringComparison.Ordinal));
    }

    [Fact]
    public void Issuer_check_reads_the_host_not_the_text()
    {
        Assert.True(DevSeedSettings.IssuerIsLocal("http://LOCALHOST:8080/auth"));
        Assert.True(DevSeedSettings.IssuerIsLocal("http://127.1.2.3/auth"));            // all of 127.0.0.0/8
        Assert.False(DevSeedSettings.IssuerIsLocal("http://localhost.example.com/auth"));
        Assert.False(DevSeedSettings.IssuerIsLocal("http://example.com/localhost"));
        Assert.False(DevSeedSettings.IssuerIsLocal("http://localhost@evil.example/auth"));   // userinfo, the host is evil.example
        Assert.False(DevSeedSettings.IssuerIsLocal("http://127.0.0.1.nip.io/auth"));
        Assert.False(DevSeedSettings.IssuerIsLocal("http://localhost./auth"));
        Assert.True(DevSeedSettings.IssuerIsLocal("http://[::ffff:127.0.0.1]/auth"));
        Assert.True(DevSeedSettings.IssuerIsLocal("not a uri"));                      // left to AddAuthOpenIddict, which refuses it
    }
}
