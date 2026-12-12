using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Tenancy;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0023 A12: safety rule 1 also counts the names a role stores while they are out of the catalog. With API keys off (the default
/// manifest) <c>keys:manage</c> is out of the catalog, and a role may still store it (spec 0005 keeps stored names).
/// </summary>
public sealed class OrgRuleOneStoredNamesTests(PostgresFixture postgres, KeyMaterialFixture keys) : TenancyTestBase(postgres, keys)
{
    private const string Dormant = PermissionCatalog.KeysManage;

    private static readonly string[] ReadOnly = ["reports:read"];

    private async Task<(Guid Company, string Token, Guid Worker, Guid Starter, Guid Carrier)> SetupAsync(params string[] managerStores)
    {
        var company = await CreateCompanyAsync("Acme");
        await AddRoleAsync(company, "manager", ["members:manage", "roles:manage", .. managerStores]);
        await AddMemberAsync(company, "mgr@acme.test", "manager");
        var starter = await AddRoleAsync(company, "starter");
        var worker = await AddMemberAsync(company, "worker@acme.test", "starter");
        var carrier = await AddRoleAsync(company, "carrier", "reports:read", Dormant);
        var token = (await SessionApi.LoginAsync(Client, "mgr@acme.test", UserPassword)).AccessToken;
        return (company, token, worker, starter, carrier);
    }

    private Task<HttpResponseMessage> ChangeRoleAsync(string token, Guid user, Guid role) =>
        TenancyApi.Send(Client, HttpMethod.Put, $"/auth/org/members/{user}/role", token, new { role_id = role });

    private Task<HttpResponseMessage> InviteAsync(string token, string email, Guid role) =>
        TenancyApi.Send(Client, HttpMethod.Post, "/auth/org/invites", token, new { email, role_id = role });

    [Fact]
    public async Task A_manager_whose_role_lacks_a_dormant_name_cannot_give_a_role_that_stores_it()
    {
        var (company, token, worker, _, carrier) = await SetupAsync("reports:read");

        using var response = await ChangeRoleAsync(token, worker, carrier);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, "permission_not_held");
        Assert.NotEqual(carrier, (await TenantOfAsync(worker)).RoleId);
        Assert.NotEqual(Guid.Empty, company);
    }

    [Fact]
    public async Task A_manager_whose_role_lacks_a_dormant_name_cannot_invite_with_a_role_that_stores_it()
    {
        var (_, token, _, _, carrier) = await SetupAsync("reports:read");

        using var response = await InviteAsync(token, "new@acme.test", carrier);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, "permission_not_held");
    }

    [Fact]
    public async Task A_manager_whose_role_lacks_a_dormant_name_cannot_edit_or_delete_a_role_that_stores_it()
    {
        var (_, token, _, _, carrier) = await SetupAsync("reports:read");

        using (var edit = await TenancyApi.Send(Client, HttpMethod.Put, $"/auth/org/roles/{carrier}", token,
            new { name = "carrier2", permissions = ReadOnly }))
        {
            await TenancyApi.AssertErrorAsync(edit, HttpStatusCode.Forbidden, "permission_not_held");
        }

        using var delete = await TenancyApi.Send(Client, HttpMethod.Delete, $"/auth/org/roles/{carrier}", token);
        await TenancyApi.AssertErrorAsync(delete, HttpStatusCode.Forbidden, "permission_not_held");
    }

    [Fact]
    public async Task A_manager_whose_role_stores_the_dormant_name_gives_and_invites()
    {
        var (_, token, worker, _, carrier) = await SetupAsync("reports:read", Dormant);

        using var give = await ChangeRoleAsync(token, worker, carrier);
        Assert.Equal(HttpStatusCode.NoContent, give.StatusCode);

        using var invite = await InviteAsync(token, "new@acme.test", carrier);
        Assert.True(invite.IsSuccessStatusCode, invite.StatusCode.ToString());
    }

    [Fact]
    public async Task A_star_holder_gives_and_invites_with_a_role_that_stores_a_dormant_name()
    {
        var company = await CreateCompanyAsync("Acme");
        await AddMemberAsync(company, "boss@acme.test", "admin");
        await AddRoleAsync(company, "starter");
        var worker = await AddMemberAsync(company, "worker@acme.test", "starter");
        var carrier = await AddRoleAsync(company, "carrier", "reports:read", Dormant);
        var token = (await SessionApi.LoginAsync(Client, "boss@acme.test", UserPassword)).AccessToken;

        using var give = await ChangeRoleAsync(token, worker, carrier);
        Assert.Equal(HttpStatusCode.NoContent, give.StatusCode);

        using var invite = await InviteAsync(token, "new@acme.test", carrier);
        Assert.True(invite.IsSuccessStatusCode, invite.StatusCode.ToString());
    }
}
