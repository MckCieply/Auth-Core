using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → Manifest: the block <c>api_keys</c> (criterion 1).</summary>
public sealed class ManifestApiKeysTests(PostgresFixture postgres, KeyMaterialFixture keys)
{
    private const string Roles = """
        permissions: [reports:read]
        default_roles:
          admin: ["*"]
          user: [reports:read]
        """;

    private static Manifest Parsed(string yaml)
    {
        var result = ManifestParser.Parse(yaml);
        Assert.Null(result.Error);
        return Assert.IsType<Manifest>(result.Manifest);
    }

    private static string Refused(string yaml)
    {
        var result = ManifestParser.Parse(yaml);
        Assert.Null(result.Manifest);
        return Assert.IsType<string>(result.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\napi_keys:\n")]
    [InlineData("\napi_keys: ~\n")]
    [InlineData("\napi_keys:\n  enabled: false\n")]
    [InlineData("\napi_keys:\n  enabled: false\n  max_lifetime_days: 30\n")]
    [InlineData("\napi_keys: {enabled: false}\n")]
    public void Absent_empty_or_false_is_off(string tail)
    {
        Assert.False(Parsed(Roles + tail).ApiKeys.Enabled);
    }

    [Fact]
    public void Enabled_true_turns_it_on_with_ninety_days()
    {
        var option = Parsed(Roles + "\napi_keys:\n  enabled: true\n").ApiKeys;

        Assert.True(option.Enabled);
        Assert.Equal(90, option.MaxLifetimeDays);
    }

    [Fact]
    public void Keys_manage_under_permissions_is_refused_with_keys_off()   // spec 0021, criterion 2
    {
        var yaml = Roles.Replace("permissions: [reports:read]", "permissions: [reports:read, keys:manage]", StringComparison.Ordinal);

        Assert.Contains("keys:manage", Refused(yaml), StringComparison.Ordinal);
        Assert.Contains("keys:manage", Refused(yaml + "\napi_keys:\n  enabled: false\n"), StringComparison.Ordinal);
    }

    [Fact]
    public void Keys_manage_under_permissions_is_accepted_with_keys_on()   // spec 0021, criterion 2
    {
        var yaml = Roles.Replace("permissions: [reports:read]", "permissions: [reports:read, keys:manage]", StringComparison.Ordinal);

        var manifest = Parsed(yaml + "\napi_keys:\n  enabled: true\n");

        Assert.Equal(1, manifest.Catalog.Permissions.Count(p => p == PermissionCatalog.KeysManage));
    }

    [Fact]
    public void Keys_manage_in_a_default_role_is_refused_with_keys_off_and_accepted_with_keys_on()   // spec 0021, criterion 2
    {
        var yaml = Roles.Replace("user: [reports:read]", "user: [reports:read, keys:manage]", StringComparison.Ordinal);

        Assert.Contains("default role 'user' holds 'keys:manage'", Refused(yaml), StringComparison.Ordinal);
        Assert.Contains("default role 'user' holds 'keys:manage'", Refused(yaml + "\napi_keys:\n  enabled: false\n"), StringComparison.Ordinal);

        var manifest = Parsed(yaml + "\napi_keys:\n  enabled: true\n");

        Assert.Contains(PermissionCatalog.KeysManage, manifest.DefaultRoles.Single(r => r.Name == "user").Permissions);
    }

    [Fact]
    public void The_catalog_holds_keys_manage_only_with_keys_on()   // spec 0021, criterion 2
    {
        Assert.DoesNotContain(PermissionCatalog.KeysManage, Parsed(Roles).Catalog.Permissions);
        Assert.Contains(PermissionCatalog.KeysManage, Parsed(Roles + "\napi_keys:\n  enabled: true\n").Catalog.Permissions);
        Assert.Contains("keys:manage", Refused(Roles + "\nprivate:\n  permissions: [keys:manage]\n"), StringComparison.Ordinal);
        // with keys on the catalog accepts the name, so only the built-in check keeps it from a personal space
        Assert.Contains("keys:manage", Refused(Roles + "\napi_keys:\n  enabled: true\nprivate:\n  permissions: [keys:manage]\n"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("30", 30)]
    [InlineData("365", 365)]
    public void The_maximum_lifetime_is_read(string text, int days)
    {
        var option = Parsed(Roles + "\napi_keys:\n  enabled: true\n  max_lifetime_days: " + text + "\n").ApiKeys;

        Assert.Equal(days, option.MaxLifetimeDays);
    }

    [Fact]
    public void A_flow_mapping_is_read()
    {
        Assert.True(Parsed(Roles + "\napi_keys: {enabled: true, max_lifetime_days: 7}\n").ApiKeys.Enabled);
    }

    [Theory]
    [InlineData("True")]
    [InlineData("TRUE")]
    [InlineData("yes")]
    [InlineData("on")]
    [InlineData("1")]
    [InlineData("\"true\"")]
    [InlineData("'true'")]
    [InlineData("''")]
    [InlineData("")]
    [InlineData("~")]
    [InlineData("!!bool true")]
    [InlineData("[true]")]
    [InlineData("{value: true}")]
    public void Any_other_spelling_of_enabled_is_invalid(string value)
    {
        Assert.Contains("api_keys.enabled", Refused(Roles + "\napi_keys:\n  enabled: " + value + "\n"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_enabled_in_a_present_block_is_invalid()
    {
        Assert.Contains("api_keys.enabled is missing", Refused(Roles + "\napi_keys:\n  max_lifetime_days: 30\n"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("366")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("030")]
    [InlineData("+30")]
    [InlineData("1e2")]
    [InlineData("'30'")]
    [InlineData("thirty")]
    [InlineData("")]
    [InlineData("1000")]
    public void A_lifetime_outside_one_to_365_or_not_whole_is_invalid(string value)
    {
        var error = Refused(Roles + "\napi_keys:\n  enabled: true\n  max_lifetime_days: " + value + "\n");

        Assert.Contains("api_keys.max_lifetime_days", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\napi_keys:\n  enabled: true\n  max_days: 30\n")]
    [InlineData("\napi_keys:\n  enabled: true\n  Enabled: true\n")]
    [InlineData("\napi_keys: {enabled: true, verifier: x}\n")]
    public void An_unknown_key_in_the_block_is_invalid(string tail)
    {
        Assert.Contains("api_keys holds the unknown key", Refused(Roles + tail), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\napi_keys: true\n")]
    [InlineData("\napi_keys: enabled\n")]
    [InlineData("\napi_keys: [enabled]\n")]
    public void A_block_that_is_not_a_mapping_is_invalid(string tail)
    {
        Assert.Contains("api_keys must be a block", Refused(Roles + tail), StringComparison.Ordinal);
    }

    [Fact]
    public void A_second_enabled_is_invalid()
    {
        Assert.NotNull(ManifestParser.Parse(Roles + "\napi_keys:\n  enabled: true\n  enabled: false\n").Error);
    }

    [Fact]
    public void The_stored_form_writes_the_block_only_when_on()
    {
        var off = Parsed(Roles).ToJson();
        var on = Parsed(Roles + "\napi_keys:\n  enabled: true\n  max_lifetime_days: 30\n").ToJson();

        Assert.DoesNotContain("api_keys", off, StringComparison.Ordinal);
        Assert.DoesNotContain("api_keys", Parsed(Roles + "\napi_keys:\n  enabled: false\n").ToJson(), StringComparison.Ordinal);
        Assert.Contains("\"api_keys\":{\"enabled\":true,\"max_lifetime_days\":30}", on, StringComparison.Ordinal);
        var read = Assert.IsType<Manifest>(Manifest.FromJson(on));
        Assert.Equal(new ApiKeysOption(true, 30), read.ApiKeys);
    }

    [Fact]
    public void A_stored_manifest_of_0_4_0_reads_as_off()
    {
        const string stored = """{"permissions":["reports:read"],"default_roles":[{"name":"admin","permissions":["*"]}],"signup":"invite-only"}""";

        var manifest = Assert.IsType<Manifest>(Manifest.FromJson(stored));

        Assert.False(manifest.ApiKeys.Enabled);
    }

    [Fact]
    public async Task An_invalid_block_keeps_the_last_valid_manifest_and_degrades_health()
    {
        var database = "auth_" + Guid.NewGuid().ToString("N");
        await using var first = new AuthAppFactory(postgres, keys, database).WithApiKeys();
        Assert.True(first.Services.GetRequiredService<ManifestHolder>().Current.ApiKeys.Enabled);

        await using var second = new AuthAppFactory(postgres, keys, database)
            .WithManifest(AuthAppFactory.DefaultManifest + "\napi_keys:\n  enabled: yes\n");
        var state = second.Services.GetRequiredService<ManifestHolder>().State;

        Assert.True(state.IsDegraded);
        Assert.True(state.Manifest.ApiKeys.Enabled);   // the last valid one stays
        using var client = second.CreateClient();
        Assert.Equal("Degraded", await client.GetStringAsync("/auth/health", TestContext.Current.CancellationToken));
    }
}
