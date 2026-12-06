using System.Net;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Api;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0021, criterion 15 (Decision 15): a key belongs to the company; its maker leaving or losing a permission changes nothing.</summary>
public sealed class OrgKeyCreatorTests(PostgresFixture postgres, KeyMaterialFixture keys) : OrgKeyTestBase(postgres, keys)
{
    private async Task<(Guid Company, SessionApi.Session Admin, Guid Maker, Guid MakerRole, string Id, string Key)> KeyOfAMemberAsync()
    {
        var (company, _, admin) = await AdminAsync();
        var (maker, role, session) = await MemberAsync(company, "maker@acme.test", PermissionCatalog.KeysManage, "reports:read");
        var created = await CreatedAsync(session, Body(permissions: ["reports:read"]));
        return (company, admin, maker, role, created.GetProperty("id").GetString()!, created.GetProperty("key").GetString()!);
    }

    private async Task AssertStillActiveAsync(string key)
    {
        using var verified = await VerifyKeyAsync(key);
        var body = await JsonAsync(verified);
        Assert.True(body["active"]!.GetValue<bool>());
        Assert.Equal(["reports:read"], body["permissions"]!.AsArray().Select(p => p!.GetValue<string>()));
    }

    private async Task<JsonElement> ItemAsync(SessionApi.Session admin, string id) =>
        (await ListAsync(admin)).GetProperty("keys").EnumerateArray().Single(k => k.GetProperty("id").GetString() == id);

    private async Task AssertRevokedByAnotherManagerAsync(SessionApi.Session admin, string id)
    {
        using var response = await KeysAsync(HttpMethod.Delete, KeysPath + "/" + id, admin);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task The_makers_removal_keeps_the_key()
    {
        var (company, admin, maker, _, id, key) = await KeyOfAMemberAsync();

        await RemoveMembershipAsync(maker, company);

        await AssertStillActiveAsync(key);
        var item = await ItemAsync(admin, id);
        Assert.Equal(JsonValueKind.Null, item.GetProperty("created_by").ValueKind);
        Assert.Equal("api", item.GetProperty("created_via").GetString());
        Assert.Equal(maker, (await RowAsync(id)).CreatedBy);   // the row keeps the id; only a current member is shown
        await AssertRevokedByAnotherManagerAsync(admin, id);
    }

    [Fact]
    public async Task The_makers_role_losing_the_permission_keeps_the_key()
    {
        var (_, admin, maker, role, id, key) = await KeyOfAMemberAsync();

        await SetRolePermissionsAsync(role, PermissionCatalog.KeysManage);

        await AssertStillActiveAsync(key);
        Assert.Equal(maker, (await ItemAsync(admin, id)).GetProperty("created_by").GetProperty("user_id").GetGuid());   // still a member
        await AssertRevokedByAnotherManagerAsync(admin, id);
    }

    [Fact]
    public async Task The_makers_account_deletion_keeps_the_key()
    {
        var (_, admin, maker, _, id, key) = await KeyOfAMemberAsync();

        // The maker also holds a personal space, so the company's removal leaves the account; the account then deletes itself from that space.
        await AddPersonalSpaceAsync(maker);
        using (var removed = await TenancyApi.Send(Client, HttpMethod.Delete, "/auth/org/members/" + maker.ToString("D"), admin.AccessToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        }

        var personal = await SessionApi.LoginAsync(Client, "maker@acme.test", UserPassword);
        Assert.Equal("personal", AccessTokens.Text(personal.AccessToken, "org_kind"));
        using (var deleted = await TenancyApi.Send(Client, HttpMethod.Delete, AccountDeletionEndpoint.Path, personal.AccessToken, new { password = UserPassword }))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        Assert.Equal(0, await InDbAsync(db => db.Users.CountAsync(u => u.Id == maker, TestContext.Current.CancellationToken)));

        await AssertStillActiveAsync(key);
        Assert.Null((await RowAsync(id)).CreatedBy);
        var item = await ItemAsync(admin, id);
        Assert.Equal(JsonValueKind.Null, item.GetProperty("created_by").ValueKind);
        Assert.Equal("api", item.GetProperty("created_via").GetString());
        await AssertRevokedByAnotherManagerAsync(admin, id);
    }
}
