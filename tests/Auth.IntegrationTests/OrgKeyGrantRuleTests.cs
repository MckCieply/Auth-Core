using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Tenancy;

namespace Auth.IntegrationTests;

/// <summary>Spec 0021 → The grant rule (criterion 9): a key can do only what its maker can do now.</summary>
public sealed class OrgKeyGrantRuleTests(PostgresFixture postgres, KeyMaterialFixture keys) : OrgKeyTestBase(postgres, keys)
{
    [Fact]
    public async Task A_manager_gives_only_what_they_hold()
    {
        var company = await CreateCompanyAsync();
        var (_, _, session) = await MemberAsync(company, "keys@acme.test", PermissionCatalog.KeysManage, "reports:read");
        var before = await WrittenAsync();

        using var refused = await KeysAsync(HttpMethod.Post, KeysPath, session, Body(permissions: ["reports:approve"]));
        await TenancyApi.AssertErrorAsync(refused, HttpStatusCode.Forbidden, TenancyErrors.PermissionNotHeld);
        using var mixed = await KeysAsync(HttpMethod.Post, KeysPath, session, Body(permissions: ["reports:read", "reports:approve"]));
        await TenancyApi.AssertErrorAsync(mixed, HttpStatusCode.Forbidden, TenancyErrors.PermissionNotHeld);
        Assert.Equal(before, await WrittenAsync());

        using var allowed = await KeysAsync(HttpMethod.Post, KeysPath, session, Body(permissions: ["reports:read"]));
        Assert.Equal(HttpStatusCode.Created, allowed.StatusCode);
    }

    [Fact]
    public async Task A_star_admin_gives_every_product_permission()
    {
        var (_, _, session) = await AdminAsync();

        using var response = await KeysAsync(
            HttpMethod.Post, KeysPath, session, Body(permissions: ["reports:read", "reports:approve", "templates:manage"]));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task A_token_that_claims_a_permission_the_role_no_longer_holds_is_refused()
    {
        var company = await CreateCompanyAsync();
        var (_, role, session) = await MemberAsync(company, "keys@acme.test", PermissionCatalog.KeysManage, "reports:read", "reports:approve");
        Assert.Contains("reports:approve", AccessTokens.Array(session.AccessToken, "permissions"));
        await SetRolePermissionsAsync(role, PermissionCatalog.KeysManage, "reports:read");
        var before = await WrittenAsync();

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session, Body(permissions: ["reports:approve"]));

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, TenancyErrors.PermissionNotHeld);
        Assert.Equal(before, await WrittenAsync());
    }
}
