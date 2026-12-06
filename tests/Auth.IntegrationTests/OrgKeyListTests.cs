using System.Net;
using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0021 → Listing (criterion 5).</summary>
public sealed class OrgKeyListTests(PostgresFixture postgres, KeyMaterialFixture keys) : OrgKeyTestBase(postgres, keys)
{
    private static readonly string[] ItemMembers =
        ["created_at", "created_by", "created_via", "expires_at", "id", "label", "permissions", "revoked_at", "state"];

    private static JsonElement Item(JsonElement list, string id) =>
        list.GetProperty("keys").EnumerateArray().Single(k => k.GetProperty("id").GetString() == id);

    [Fact]
    public async Task The_list_has_its_shape_newest_first()
    {
        var (company, adminId, session) = await AdminAsync();
        var cli = await CreateKeyAsync(company);   // the operator's, now
        var made = (await InsertKeysAsync(company, 1, ApiKeyCommands.Active, ApiKey.ViaApi, adminId))[0];   // an hour ago
        var revoked = (await InsertKeysAsync(company, 1, ApiKeyCommands.Revoked, newestAgo: TimeSpan.FromHours(2)))[0];
        var expired = (await InsertKeysAsync(company, 1, ApiKeyCommands.Expired, newestAgo: TimeSpan.FromHours(3)))[0];

        var list = await ListAsync(session);

        Assert.Equal(["active_limit", "keys", "max_lifetime_days"], list.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(100, list.GetProperty("active_limit").GetInt32());
        Assert.Equal(90, list.GetProperty("max_lifetime_days").GetInt32());
        Assert.Equal([cli.Id, made, revoked, expired], list.GetProperty("keys").EnumerateArray().Select(k => k.GetProperty("id").GetString()!));
        foreach (var item in list.GetProperty("keys").EnumerateArray())
        {
            Assert.Equal(ItemMembers, item.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        }

        var row = await RowAsync(made);
        var mine = Item(list, made);
        Assert.Equal("active 0", mine.GetProperty("label").GetString());
        Assert.Equal(["reports:read"], Strings(mine.GetProperty("permissions")));
        Assert.Equal(ApiKeyCommands.Active, mine.GetProperty("state").GetString());
        Assert.Equal(ApiKeyFormat.Timestamp(row.CreatedAt), mine.GetProperty("created_at").GetString());
        Assert.Equal(ApiKeyFormat.Timestamp(row.ExpiresAt), mine.GetProperty("expires_at").GetString());
        Assert.Equal(JsonValueKind.Null, mine.GetProperty("revoked_at").ValueKind);
        Assert.Equal("api", mine.GetProperty("created_via").GetString());
        Assert.Equal(adminId, mine.GetProperty("created_by").GetProperty("user_id").GetGuid());
        Assert.Equal(AdminEmail, mine.GetProperty("created_by").GetProperty("email").GetString());

        Assert.Equal("cli", Item(list, cli.Id).GetProperty("created_via").GetString());
        Assert.Equal(JsonValueKind.Null, Item(list, cli.Id).GetProperty("created_by").ValueKind);
        Assert.Equal(ApiKeyCommands.Revoked, Item(list, revoked).GetProperty("state").GetString());
        Assert.Equal(ApiKeyFormat.Timestamp((await RowAsync(revoked)).RevokedAt!.Value), Item(list, revoked).GetProperty("revoked_at").GetString());
        Assert.Equal(ApiKeyCommands.Expired, Item(list, expired).GetProperty("state").GetString());
    }

    [Fact]
    public async Task A_maker_who_is_gone_is_shown_as_nobody()
    {
        var (company, _, session) = await AdminAsync();
        var (removed, _, _) = await MemberAsync(company, "left@acme.test", "reports:read");
        var (deleted, _, _) = await MemberAsync(company, "deleted@acme.test", "reports:read");
        var ofRemoved = (await InsertKeysAsync(company, 1, ApiKeyCommands.Active, ApiKey.ViaApi, removed))[0];
        var ofDeleted = (await InsertKeysAsync(company, 1, ApiKeyCommands.Active, ApiKey.ViaApi, deleted))[0];
        await RemoveMembershipAsync(removed, company);
        await InDbAsync(db => db.Users.Where(u => u.Id == deleted).ExecuteDeleteAsync(TestContext.Current.CancellationToken));

        var list = await ListAsync(session);

        Assert.Equal(JsonValueKind.Null, Item(list, ofRemoved).GetProperty("created_by").ValueKind);
        Assert.Equal("api", Item(list, ofRemoved).GetProperty("created_via").GetString());
        Assert.Equal(JsonValueKind.Null, Item(list, ofDeleted).GetProperty("created_by").ValueKind);
        Assert.Null((await RowAsync(ofDeleted)).CreatedBy);
    }

    [Fact]
    public async Task Permissions_the_catalog_no_longer_has_are_not_shown()
    {
        var (company, _, session) = await AdminAsync();
        var id = (await InsertKeysAsync(company, 1, ApiKeyCommands.Active, permissions: ["reports:read", "gone:away"]))[0];

        Assert.Equal(["reports:read"], Strings(Item(await ListAsync(session), id).GetProperty("permissions")));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(120)]
    public async Task Every_active_key_and_the_newest_hundred_others_are_listed(int active)
    {
        var (company, _, session) = await AdminAsync();
        var actives = await InsertKeysAsync(company, active, ApiKeyCommands.Active, newestAgo: TimeSpan.FromDays(2));   // older than every revoked key
        var revoked = await InsertKeysAsync(company, 150, ApiKeyCommands.Revoked);

        var ids = (await ListAsync(session)).GetProperty("keys").EnumerateArray().Select(k => k.GetProperty("id").GetString()!).ToList();

        Assert.Equal(active + 100, ids.Count);
        Assert.Equal([.. revoked.Take(100), .. actives], ids);
    }

    [Fact]
    public async Task A_key_both_revoked_and_expired_is_revoked()
    {
        var (company, _, session) = await AdminAsync();
        var now = Clock.GetUtcNow();
        var id = ApiKeyFormat.NewKey().Id;
        await InDbAsync(async db =>
        {
            db.ApiKeys.Add(new ApiKey
            {
                Id = id, CompanyId = company, Label = "both", Permissions = ["reports:read"], SecretHash = ApiKeyFormat.Hash(ApiKeyFormat.NewKey().Key),
                CreatedAt = now.AddDays(-10), ExpiresAt = now.AddDays(-5), RevokedAt = now.AddDays(-7), CreatedVia = ApiKey.ViaCli,
            });
            return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });

        Assert.Equal(ApiKeyCommands.Revoked, Item(await ListAsync(session), id).GetProperty("state").GetString());
    }

    [Fact]
    public async Task Active_keys_newer_and_older_than_the_others_are_merged_newest_first()
    {
        var (company, _, session) = await AdminAsync();
        var older = await InsertKeysAsync(company, 2, ApiKeyCommands.Active, newestAgo: TimeSpan.FromDays(2));
        var others = await InsertKeysAsync(company, 3, ApiKeyCommands.Revoked, newestAgo: TimeSpan.FromHours(1));
        var newer = await InsertKeysAsync(company, 2, ApiKeyCommands.Active, newestAgo: TimeSpan.FromMinutes(10));

        var ids = (await ListAsync(session)).GetProperty("keys").EnumerateArray().Select(k => k.GetProperty("id").GetString()!).ToList();

        Assert.Equal([.. newer, .. others, .. older], ids);
    }

    [Fact]
    public async Task Keys_with_the_same_creation_time_are_ordered_by_id_ordinally_and_cut_the_same_way()
    {
        var (company, _, session) = await AdminAsync();
        var now = Clock.GetUtcNow();
        var at = new DateTimeOffset(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero).AddHours(-1);
        // 101 revoked keys of one instant: "B..." sorts first ordinally, last in a linguistic collation, so the cut of 100 shows which rule ran.
        var ids = new List<string> { "B000000000000000" };
        ids.AddRange(Enumerable.Range(0, 100).Select(i => "a" + i.ToString("D15", System.Globalization.CultureInfo.InvariantCulture)));
        await InDbAsync(async db =>
        {
            foreach (var id in ids)
            {
                db.ApiKeys.Add(new ApiKey
                {
                    Id = id, CompanyId = company, Label = id, Permissions = ["reports:read"], SecretHash = ApiKeyFormat.Hash(ApiKeyFormat.NewKey().Key),
                    CreatedAt = at, ExpiresAt = now.AddDays(30), RevokedAt = now.AddMinutes(-1), CreatedVia = ApiKey.ViaCli,
                });
            }

            return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });

        var listed = (await ListAsync(session)).GetProperty("keys").EnumerateArray().Select(k => k.GetProperty("id").GetString()!).ToList();

        Assert.Equal(ids.Take(100).Order(StringComparer.Ordinal), listed);
        Assert.DoesNotContain("a000000000000099", listed);
    }

    [Fact]
    public async Task Keys_of_another_company_are_never_listed()
    {
        var (company, _, session) = await AdminAsync();
        var other = await CreateCompanyAsync("Other");
        await InsertKeysAsync(other, 2, ApiKeyCommands.Active);
        await InsertKeysAsync(other, 1, ApiKeyCommands.Revoked);
        var own = await InsertKeysAsync(company, 1, ApiKeyCommands.Active);

        Assert.Equal(own, (await ListAsync(session)).GetProperty("keys").EnumerateArray().Select(k => k.GetProperty("id").GetString()!));
    }

    [Fact]
    public async Task No_answer_holds_the_key_its_secret_or_its_hash()
    {
        var (company, _, session) = await AdminAsync();
        var key = await CreateKeyAsync(company);

        using var response = await KeysAsync(HttpMethod.Get, KeysPath, session);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Contains(key.Id, text, StringComparison.Ordinal);
        foreach (var secret in SecretsOf(key.Key))
        {
            Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        }
    }
}
