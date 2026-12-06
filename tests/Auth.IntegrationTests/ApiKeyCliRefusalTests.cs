using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Admin;
using Auth.Server.Audit;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → Operator CLI: every refusal of <c>create-key</c>, in its order, writes nothing (criterion 4).</summary>
public sealed class ApiKeyCliRefusalTests : AuditTestBase
{
    public ApiKeyCliRefusalTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        Factory.WithApiKeys(maxLifetimeDays: 60);
    }

    private async Task AssertRefusedAsync(string code, string org, string label, string permissions, string days)
    {
        var auditBefore = (await AuditAsync()).Count;

        var run = await OperatorCli.RunAsync(Factory, "create-key", "--org", org, "--label", label, "--permissions", permissions, "--days", days);

        Assert.Equal(AdminCli.Refused, run.Exit);
        Assert.Equal("error: " + code, run.Error.TrimEnd());
        Assert.Equal("", run.Out);
        Assert.Equal(0, await InDbAsync(db => db.ApiKeys.CountAsync(TestContext.Current.CancellationToken)));
        Assert.Equal(auditBefore, (await AuditAsync()).Count);
    }

    [Fact]
    public async Task Off_is_api_keys_disabled_before_anything_else()
    {
        Factory.WithManifest(AuthAppFactory.DefaultManifest);

        await AssertRefusedAsync("api_keys_disabled", Guid.NewGuid().ToString("D"), "", "", "0");
    }

    [Fact]
    public async Task An_unknown_company_a_personal_space_or_a_malformed_id_is_not_found()
    {
        var (_, personal) = await CreatePrivateAccountAsync("private@example.com");   // its personal space

        await AssertRefusedAsync("not_found", Guid.NewGuid().ToString("D"), "", "", "0");
        await AssertRefusedAsync("not_found", personal.ToString("D"), "ok", "reports:read", "1");
        await AssertRefusedAsync("not_found", "not-a-guid", "ok", "reports:read", "1");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" leading")]
    [InlineData("trailing ")]
    [InlineData("tab\there")]
    public async Task A_label_that_breaks_the_name_rule_is_invalid_label(string label)
    {
        var org = (await CreateCompanyAsync()).ToString("D");

        await AssertRefusedAsync("invalid_label", org, label, "", "0");
    }

    [Fact]
    public async Task A_label_too_long_or_with_a_format_character_is_invalid_label()
    {
        var org = (await CreateCompanyAsync()).ToString("D");

        await AssertRefusedAsync("invalid_label", org, new string('a', 101), "reports:read", "1");
        await AssertRefusedAsync("invalid_label", org, "admin" + (char)0x200B, "reports:read", "1");
    }

    [Theory]
    [InlineData("")]
    [InlineData(",")]
    [InlineData("reports:read,")]
    [InlineData("reports:read,,reports:approve")]
    [InlineData("reports:read,reports:read")]
    [InlineData("reports:write")]
    [InlineData("*")]
    [InlineData("reports:read,*")]
    [InlineData("members:manage")]
    [InlineData("roles:manage")]
    [InlineData("org:manage")]
    [InlineData("org:delete")]
    [InlineData("keys:manage")]
    [InlineData(" reports:read")]
    public async Task A_bad_permission_list_is_invalid_permissions(string permissions)
    {
        var org = (await CreateCompanyAsync()).ToString("D");

        await AssertRefusedAsync("invalid_permissions", org, "ok", permissions, "0");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("61")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("1.5")]
    [InlineData("ten")]
    [InlineData("")]
    [InlineData(" 5")]
    [InlineData("99999999999999999999")]
    [InlineData("3000000000")]
    public async Task A_lifetime_outside_one_to_the_maximum_is_invalid_lifetime(string days)
    {
        var org = (await CreateCompanyAsync()).ToString("D");

        await AssertRefusedAsync("invalid_lifetime", org, "ok", "reports:read", days);
    }

    [Fact]
    public async Task The_maximum_itself_is_accepted()
    {
        var org = (await CreateCompanyAsync()).ToString("D");

        var run = await OperatorCli.RunAsync(Factory, "create-key", "--org", org, "--label", "ok", "--permissions", "reports:read", "--days", "60");

        Assert.Equal(AdminCli.Done, run.Exit);
        Assert.Single(await AuditAsync(AuditKinds.ApiKeyCreated));
    }
}
