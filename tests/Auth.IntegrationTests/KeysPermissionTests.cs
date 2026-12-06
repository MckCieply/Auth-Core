using System.Net;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Tenancy;

namespace Auth.IntegrationTests;

/// <summary>Spec 0021 → The permission (criterion 2): <c>keys:manage</c> exists while keys are on, and only then.</summary>
public sealed class KeysPermissionTests(PostgresFixture postgres, KeyMaterialFixture keys) : ApiKeyTestBase(postgres, keys)
{
    private static readonly string[] ReportsOnly = ["reports:read"];

    private static string[] Strings(JsonElement array) => [.. array.EnumerateArray().Select(e => e.GetString()!)];

    private static async Task<string[]> CatalogAsync(HttpClient client, string token) =>
        Strings((await TenancyApi.ReadOkAsync(await TenancyApi.Get(client, "/auth/org/roles", token))).GetProperty("catalog"));

    private static async Task<string[]> MePermissionsAsync(HttpClient client, string token) =>
        Strings((await TenancyApi.ReadOkAsync(await TenancyApi.Get(client, "/auth/me", token))).GetProperty("permissions"));

    [Fact]
    public async Task With_keys_on_the_catalog_lists_it_and_a_star_role_grants_it()
    {
        var (company, _, token) = await CompanyWithAdminAsync();
        _ = company;

        Assert.Contains(PermissionCatalog.KeysManage, await CatalogAsync(Client, token));
        Assert.Contains(PermissionCatalog.KeysManage, await MePermissionsAsync(Client, token));
        var session = await SessionApi.LoginAsync(Client, "boss@acme.test", UserPassword);
        Assert.Contains(PermissionCatalog.KeysManage, AccessTokens.Array(session.AccessToken, "permissions"));
    }

    [Fact]
    public async Task A_role_manager_without_it_cannot_give_it()
    {
        var company = await CreateCompanyAsync();
        var managerRole = await AddRoleAsync(company, "Role manager", PermissionCatalog.RolesManage);
        var manager = await AddMemberAsync(company, "roles@acme.test", "user");
        await SetMemberRoleAsync(manager, managerRole);
        var session = await SessionApi.LoginAsync(Client, "roles@acme.test", UserPassword);

        using var response = await TenancyApi.Send(
            Client, HttpMethod.Post, "/auth/org/roles", session.AccessToken, new { name = "Keys", permissions = new[] { PermissionCatalog.KeysManage } });

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, TenancyErrors.PermissionNotHeld);
    }

    [Fact]
    public async Task A_personal_space_never_holds_it()
    {
        await CreatePrivateAccountAsync("solo@private.test");
        var session = await SessionApi.LoginAsync(Client, "solo@private.test", UserPassword);

        Assert.DoesNotContain(PermissionCatalog.KeysManage, await MePermissionsAsync(Client, session.AccessToken));
        Assert.DoesNotContain(PermissionCatalog.KeysManage, AccessTokens.Array(session.AccessToken, "permissions"));
    }

    [Fact]
    public async Task With_keys_off_a_stored_role_grants_nothing_and_saving_it_is_refused_then_on_again_it_grants()
    {
        var company = await CreateCompanyAsync();
        var keysRole = await AddRoleAsync(company, "Keys", PermissionCatalog.KeysManage, "reports:read");
        var member = await AddMemberAsync(company, "keys@acme.test", "user");
        await SetMemberRoleAsync(member, keysRole);
        await AddMemberAsync(company, "boss@acme.test", "admin");

        await using (var off = new AuthAppFactory(Postgres, Keys, Factory.DatabaseName).WithClock(Clock))
        {
            using var client = SessionApi.CreateClient(off);
            var keeper = await SessionApi.LoginAsync(client, "keys@acme.test", UserPassword);
            Assert.Equal(["reports:read"], await MePermissionsAsync(client, keeper.AccessToken));
            Assert.Equal(["reports:read"], AccessTokens.Array(keeper.AccessToken, "permissions"));

            var admin = await SessionApi.LoginAsync(client, "boss@acme.test", UserPassword);
            Assert.DoesNotContain(PermissionCatalog.KeysManage, await CatalogAsync(client, admin.AccessToken));
            Assert.DoesNotContain(PermissionCatalog.KeysManage, await MePermissionsAsync(client, admin.AccessToken));
            var roles = await TenancyApi.ReadOkAsync(await TenancyApi.Get(client, "/auth/org/roles", admin.AccessToken));
            var shown = roles.GetProperty("roles").EnumerateArray().Single(r => r.GetProperty("name").GetString() == "Keys");
            Assert.Equal(["reports:read"], Strings(shown.GetProperty("permissions")));

            using var saved = await TenancyApi.Send(
                client, HttpMethod.Put, "/auth/org/roles/" + keysRole.ToString("D"), admin.AccessToken,
                new { name = "Keys", permissions = new[] { PermissionCatalog.KeysManage } });
            await TenancyApi.AssertErrorAsync(saved, HttpStatusCode.BadRequest, TenancyErrors.UnknownPermission);
        }

        var again = await SessionApi.LoginAsync(Client, "keys@acme.test", UserPassword);   // this class's host: keys on
        Assert.Equal([PermissionCatalog.KeysManage, "reports:read"], await MePermissionsAsync(Client, again.AccessToken));
    }

    [Fact]
    public async Task With_keys_off_a_role_replaced_without_it_loses_the_stored_name_for_good()   // spec 0021, "While keys are off"
    {
        var company = await CreateCompanyAsync();
        var keysRole = await AddRoleAsync(company, "Keys", PermissionCatalog.KeysManage, "reports:read");
        var member = await AddMemberAsync(company, "keys@acme.test", "user");
        await SetMemberRoleAsync(member, keysRole);
        await AddMemberAsync(company, "boss@acme.test", "admin");

        await using (var off = new AuthAppFactory(Postgres, Keys, Factory.DatabaseName).WithClock(Clock))
        {
            using var client = SessionApi.CreateClient(off);
            var admin = await SessionApi.LoginAsync(client, "boss@acme.test", UserPassword);

            using var saved = await TenancyApi.Send(
                client, HttpMethod.Put, "/auth/org/roles/" + keysRole.ToString("D"), admin.AccessToken,
                new { name = "Keys", permissions = ReportsOnly });
            Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        }

        var again = await SessionApi.LoginAsync(Client, "keys@acme.test", UserPassword);   // this class's host: keys on
        Assert.Equal(["reports:read"], await MePermissionsAsync(Client, again.AccessToken));
    }
}
