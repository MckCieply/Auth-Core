using Auth.IntegrationTests.Infrastructure;
using Auth.Infrastructure.Persistence;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 3: the block <c>mcp</c> of the manifest, stored and read back.</summary>
public sealed class McpManifestTests(PostgresFixture postgres, KeyMaterialFixture keys) : MailTestBase(postgres, keys)
{
    [Fact]
    public void A_manifest_without_the_block_stores_as_in_0_6_0()
    {
        var manifest = ManifestParser.Parse(AuthAppFactory.DefaultManifest).Manifest!;

        Assert.DoesNotContain("mcp", manifest.ToJson(), StringComparison.Ordinal);
    }

    [Fact]
    public void An_off_block_stores_as_in_0_6_0()
    {
        var with = ManifestParser.Parse(AuthAppFactory.DefaultManifest + "\nmcp:\n  enabled: false\n").Manifest!;
        var without = ManifestParser.Parse(AuthAppFactory.DefaultManifest).Manifest!;

        Assert.Equal(without.ToJson(), with.ToJson());
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void An_on_block_round_trips(bool self, bool dynamic)
    {
        var yaml = AuthAppFactory.DefaultManifest + AuthAppFactory.McpBlock(self, dynamic);
        var manifest = ManifestParser.Parse(yaml).Manifest!;

        var back = Manifest.FromJson(manifest.ToJson())!;

        Assert.Equal(new McpOption(true, self, dynamic), back.Mcp);
        Assert.Equal(manifest.ToJson(), back.ToJson());
    }

    [Fact]
    public async Task A_bad_block_keeps_the_last_valid_manifest_and_health_is_degraded()
    {
        Factory.WithManifest(AuthAppFactory.DefaultManifest + "\nmcp:\n  enabled: true\n  colour: blue\n");

        using var health = await Client.GetAsync("/auth/health", TestContext.Current.CancellationToken);
        var stored = await InDbAsync(db => db.ActiveManifests.AsNoTracking().CountAsync(TestContext.Current.CancellationToken));

        Assert.Equal("Degraded", await health.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, stored);   // a first start with an invalid file activates nothing, as ManifestActivationTests pins
    }
}
