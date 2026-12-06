using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;
using Auth.Server.Tenancy;
using Microsoft.Extensions.Logging;

namespace Auth.IntegrationTests;

/// <summary>Spec 0021 → <c>DELETE /auth/org/keys/{id}</c> (criterion 13).</summary>
public sealed class OrgKeyRevokeTests(PostgresFixture postgres, KeyMaterialFixture keys) : OrgKeyTestBase(postgres, keys)
{
    private static string KeyPath(string id) => KeysPath + "/" + id;

    private async Task<HttpResponseMessage> RevokeAsync(SessionApi.Session session, string id) =>
        await KeysAsync(HttpMethod.Delete, KeyPath(id), session);

    [Fact]
    public async Task A_revocation_sets_the_time_writes_the_audit_row_and_the_key_stops_verifying()
    {
        var (company, adminId, session) = await AdminAsync();
        var created = await CreatedAsync(session);
        var id = created.GetProperty("id").GetString()!;
        var key = created.GetProperty("key").GetString()!;
        Clock.Advance(TimeSpan.FromMinutes(1));

        using (var response = await RevokeAsync(session, id))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        var revokedAt = (await RowAsync(id)).RevokedAt!.Value;
        Assert.InRange((revokedAt - Clock.GetUtcNow()).Duration(), TimeSpan.Zero, TimeSpan.FromMilliseconds(1));   // the database keeps microseconds
        var audit = await SingleAsync(AuditKinds.ApiKeyRevoked);
        Assert.Equal(adminId, audit.ActorUserId);
        Assert.Equal(company, audit.OrgId);
        Assert.Equal("Acme", audit.OrgName);
        Assert.Equal(["key_id", "via"], AuditApi.DetailNames(audit));
        Assert.Equal(id, AuditApi.Text(audit, "key_id"));
        Assert.Equal("api", AuditApi.Text(audit, "via"));

        using var verified = await VerifyKeyAsync(key);
        Assert.False((await JsonAsync(verified))["active"]!.GetValue<bool>());
        await AssertNoSecretsAsync(SecretsOf(key));
    }

    [Fact]
    public async Task A_second_revocation_answers_204_and_writes_nothing()
    {
        var (_, _, session) = await AdminAsync();
        var id = (await CreatedAsync(session)).GetProperty("id").GetString()!;
        (await RevokeAsync(session, id)).Dispose();
        var revokedAt = (await RowAsync(id)).RevokedAt;
        var before = await WrittenAsync();
        Clock.Advance(TimeSpan.FromMinutes(1));

        using var again = await RevokeAsync(session, id);

        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        Assert.Equal(before, await WrittenAsync());
        Assert.Equal(revokedAt, (await RowAsync(id)).RevokedAt);
    }

    [Fact]
    public async Task An_expired_key_is_revoked_and_written()
    {
        var (company, _, session) = await AdminAsync();
        var id = (await InsertKeysAsync(company, 1, ApiKeyCommands.Expired))[0];

        using var response = await RevokeAsync(session, id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.NotNull((await RowAsync(id)).RevokedAt);
        Assert.Single(await AuditAsync(AuditKinds.ApiKeyRevoked));
    }

    [Fact]
    public async Task A_key_of_another_company_is_not_found()   // Review Focus 4
    {
        var (_, _, session) = await AdminAsync();
        var other = await CreateCompanyAsync("Other");
        var theirs = await CreateKeyAsync(other);
        var before = await WrittenAsync();

        using var response = await RevokeAsync(session, theirs.Id);

        await AssertNotFoundAsync(response);
        Assert.Equal(before, await WrittenAsync());
        Assert.Null((await RowAsync(theirs.Id)).RevokedAt);
        using var verified = await VerifyKeyAsync(theirs.Key);
        Assert.True((await JsonAsync(verified))["active"]!.GetValue<bool>());
    }

    public static TheoryData<string> NotKeyIds => new()
    {
        "short",
        "abcdefghijklmnopq",            // 17
        "ABCDEFGHIJKLMNOP",             // 16, upper case
        "abcdefghijklmno_",             // 16, not the alphabet
        "abcdefghijklmn%C3%A9",         // 15 characters and an encoded one
    };

    [Theory]
    [MemberData(nameof(NotKeyIds))]
    public async Task A_malformed_id_is_not_found(string id)
    {
        var (_, _, session) = await AdminAsync();
        var before = await WrittenAsync();

        using var response = await RevokeAsync(session, id);

        await AssertNotFoundAsync(response);
        Assert.Equal(before, await WrittenAsync());
    }

    [Theory]
    [InlineData("ABCDEFGHIJKLMNOP")]
    [InlineData("abcdefghijklmno_")]
    public async Task A_malformed_id_is_judged_before_the_company_lock_is_asked_for(string id)   // spec 0021: 404 before any read
    {
        var (company, _, session) = await AdminAsync();
        var before = await WrittenAsync();

        await using var held = await HeldLock.CompanyAsync(Factory, company);
        using var response = await RevokeAsync(session, id).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);   // answers while the lock is held

        await AssertNotFoundAsync(response);
        await held.ReleaseAsync();
        Assert.Equal(before, await WrittenAsync());
    }

    [Fact]
    public async Task A_key_revoked_elsewhere_while_the_request_waits_for_its_row_is_not_written_again()   // FOR UPDATE alone: the CLI takes no company lock
    {
        var (_, _, session) = await AdminAsync();
        var id = (await CreatedAsync(session)).GetProperty("id").GetString()!;
        var before = await WrittenAsync();

        await using var held = await HeldLock.ApiKeyRowAsync(Factory, id);
        var pending = RevokeAsync(session, id);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (await HeldLock.RowLockWaitersAsync(Factory) < 1)
        {
            Assert.False(pending.IsCompleted, "the request finished without queueing behind the row");
            Assert.True(DateTime.UtcNow < deadline, "the request never queued behind the row");
            await Task.Delay(25, TestContext.Current.CancellationToken);
        }

        await held.RevokeApiKeyAsync(id, Clock.GetUtcNow());
        await held.ReleaseAsync();

        using var response = await pending.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(before, await WrittenAsync());
        Assert.Empty(await AuditAsync(AuditKinds.ApiKeyRevoked));
    }

    [Fact]
    public async Task An_unknown_id_is_not_found()
    {
        var (_, _, session) = await AdminAsync();
        var before = await WrittenAsync();

        using var response = await RevokeAsync(session, ApiKeyFormat.NewKey().Id);

        await AssertNotFoundAsync(response);
        Assert.Equal(before, await WrittenAsync());
    }

    [Fact]
    public async Task A_whole_key_in_the_path_is_not_found_and_is_in_no_log_line_under_the_shipped_configuration()
    {
        var (_, _, session) = await AdminAsync();
        var created = await CreatedAsync(session);
        var key = created.GetProperty("key").GetString()!;
        var before = await WrittenAsync();

        using var response = await RevokeAsync(session, key);

        await AssertNotFoundAsync(response);
        Assert.Equal(before, await WrittenAsync());
        Assert.Null((await RowAsync(created.GetProperty("id").GetString()!)).RevokedAt);

        // The host of this class reads appsettings.json as shipped: Microsoft.AspNetCore at Warning (Decision 17).
        Assert.DoesNotContain(Logs.Entries, e => e.Category.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) && e.Level < LogLevel.Warning);
        foreach (var secret in SecretsOf(key))
        {
            Assert.DoesNotContain(secret, Logs.Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Two_revocations_at_once_write_one_row()   // Review Focus 3
    {
        var (company, _, session) = await AdminAsync();
        var id = (await CreatedAsync(session)).GetProperty("id").GetString()!;

        await using var held = await HeldLock.CompanyAsync(Factory, company);
        var first = RevokeAsync(session, id);
        var second = RevokeAsync(session, id);
        await HeldLock.WaitForWaitersAsync(Factory, 2, first, second);
        await held.ReleaseAsync();

        using var a = await first;
        using var b = await second;
        Assert.Equal(HttpStatusCode.NoContent, a.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, b.StatusCode);
        Assert.Single(await AuditAsync(AuditKinds.ApiKeyRevoked));
    }

    [Fact]
    public async Task A_manager_revokes_a_key_of_the_operator_and_one_with_a_permission_they_lack()
    {
        var (company, _, admin) = await AdminAsync();
        var cli = await CreateKeyAsync(company, "templates:manage");
        var wider = (await CreatedAsync(admin, Body(permissions: ["reports:approve"]))).GetProperty("id").GetString()!;
        var (managerId, _, manager) = await MemberAsync(company, "keys@acme.test", PermissionCatalog.KeysManage, "reports:read");

        using (var first = await RevokeAsync(manager, cli.Id))
        {
            Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        }

        using (var second = await RevokeAsync(manager, wider))
        {
            Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        }

        Assert.NotNull((await RowAsync(cli.Id)).RevokedAt);
        Assert.NotNull((await RowAsync(wider)).RevokedAt);
        var rows = await AuditAsync(AuditKinds.ApiKeyRevoked);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.Equal(managerId, row.ActorUserId);   // the revoker, not the maker (Decision 6)
            Assert.Equal("api", AuditApi.Text(row, "via"));
        });
        Assert.Contains(rows, row => AuditApi.Text(row, "key_id") == cli.Id);
    }

    private static async Task AssertNotFoundAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("""{"error":"not_found"}""", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }
}
