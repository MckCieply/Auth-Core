using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Admin;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0020 → Audit events (criterion 20): the four kinds, each written with the fields of the spec, and no key, secret part, hash or
/// verifier secret in any column of any row.
/// </summary>
public sealed class ApiKeyAuditTests(PostgresFixture postgres, KeyMaterialFixture keys) : OrgKeyTestBase(postgres, keys)
{
    [Fact]
    public void The_four_kinds_are_in_the_catalog()
    {
        Assert.Equal("api_key.created", AuditKinds.ApiKeyCreated);
        Assert.Equal("api_key.revoked", AuditKinds.ApiKeyRevoked);
        Assert.Equal("api_key.expired", AuditKinds.ApiKeyExpired);
        Assert.Equal("api_key.verification_refused", AuditKinds.ApiKeyVerificationRefused);
        foreach (var kind in new[] { AuditKinds.ApiKeyCreated, AuditKinds.ApiKeyRevoked, AuditKinds.ApiKeyExpired, AuditKinds.ApiKeyVerificationRefused })
        {
            Assert.Contains(kind, AuditKinds.All);
        }
    }

    [Fact]
    public async Task Every_kind_is_written_as_specified_and_no_row_holds_a_secret()
    {
        var org = await CreateCompanyAsync();
        var key = await CreateKeyAsync(org);
        var expiresAt = Clock.GetUtcNow().AddMinutes(-2);
        var old = await InsertKeyAsync(org, expiresAt);
        var wrongSecret = key.Key[..26] + ApiKeyFormat.NewKey().Key[26..];
        var unknown = ApiKeyFormat.NewKey().Key;
        var wrongVerifier = "wrong-verifier-" + Guid.NewGuid().ToString("N");

        using (var active = await VerifyKeyAsync(key.Key))
        {
            Assert.True((await JsonAsync(active))["active"]!.GetValue<bool>());
        }

        (await VerifyKeyAsync(wrongSecret)).Dispose();
        (await VerifyKeyAsync(unknown)).Dispose();
        (await VerifyKeyAsync(old.Key)).Dispose();
        using (var refused = await VerifyAsync(new { key = key.Key, client_ip = EndClient }, [wrongVerifier]))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        }

        Assert.Equal(AdminCli.Done, (await OperatorCli.RunAsync(Factory, "revoke-key", "--key", key.Id)).Exit);
        (await VerifyKeyAsync(key.Key)).Dispose();
        Assert.Equal(1, await Factory.Services.GetRequiredService<ApiKeyExpiryRecorder>().RecordOnceAsync(TestContext.Current.CancellationToken));

        var created = await SingleAsync(AuditKinds.ApiKeyCreated);
        Assert.Equal((org, "Acme", key.Id, key.Expires, "cli"), (created.OrgId, created.OrgName, AuditApi.Text(created, "key_id"), AuditApi.Text(created, "expires_at"), AuditApi.Text(created, "via")));
        Assert.Equal(["expires_at", "key_id", "label", "permissions", "via"], AuditApi.DetailNames(created));

        var revoked = await SingleAsync(AuditKinds.ApiKeyRevoked);
        Assert.Equal((org, "Acme", key.Id, "cli"), (revoked.OrgId, revoked.OrgName, AuditApi.Text(revoked, "key_id"), AuditApi.Text(revoked, "via")));
        Assert.Equal(["key_id", "via"], AuditApi.DetailNames(revoked));

        var expired = await SingleAsync(AuditKinds.ApiKeyExpired);
        Assert.Equal((org, old.Id, ApiKeyFormat.Timestamp(expiresAt)), (expired.OrgId, AuditApi.Text(expired, "key_id"), AuditApi.Text(expired, "expires_at")));
        Assert.Equal(["expires_at", "key_id"], AuditApi.DetailNames(expired));

        // The refusals share one instant (the clock stands still): compared as a sorted list, never by position.
        var refusals = (await AuditAsync(AuditKinds.ApiKeyVerificationRefused))
            .Select(r => (Reason: AuditApi.Text(r, "reason")!, KeyId: AuditApi.Text(r, "key_id"), r.OrgId, r.ClientIp, Caller: AuditApi.Text(r, "caller_ip")))
            .Order()
            .ToList();
        var expected = new List<(string Reason, string? KeyId, Guid? OrgId, string? ClientIp, string? Caller)>
        {
            (RefusalReasons.WrongSecret, key.Id, org, EndClient, BackendAddress),
            (RefusalReasons.Unknown, null, null, EndClient, BackendAddress),
            (RefusalReasons.Expired, old.Id, org, EndClient, BackendAddress),
            (RefusalReasons.InvalidVerifier, null, null, BackendAddress, BackendAddress),
            (RefusalReasons.Revoked, key.Id, org, EndClient, BackendAddress),
        }.Order().ToList();
        Assert.Equal(expected, refusals);
        Assert.All(await AuditAsync(), row => Assert.Null(row.TargetId));

        var secrets = new List<string> { Factory.VerifierSecret, wrongVerifier };
        foreach (var whole in new[] { key.Key, old.Key, wrongSecret, unknown })
        {
            var hash = ApiKeyFormat.Hash(whole);
            secrets.AddRange([whole, whole[26..], Convert.ToHexString(hash), Convert.ToHexStringLower(hash), Convert.ToBase64String(hash)]);
        }

        await AssertNoSecretsAsync([.. secrets]);
    }

    [Fact]
    public async Task The_flows_of_the_key_manager_leave_no_secret_in_any_row()   // spec 0021, criterion 16
    {
        var (_, _, session) = await AdminAsync();
        var created = await CreatedAsync(session);
        var id = created.GetProperty("id").GetString()!;
        var key = created.GetProperty("key").GetString()!;
        (await KeysAsync(HttpMethod.Get, KeysPath, session)).Dispose();
        foreach (var (body, _) in OrgKeyCreateTests.RefusedBodies)
        {
            (await KeysRawAsync(HttpMethod.Post, KeysPath, session, body)).Dispose();
        }

        (await KeysAsync(HttpMethod.Delete, KeysPath + "/" + key, session)).Dispose();   // the whole key in the path: 404
        (await KeysAsync(HttpMethod.Delete, KeysPath + "/" + id, session)).Dispose();
        (await KeysAsync(HttpMethod.Delete, KeysPath + "/" + id, session)).Dispose();

        Assert.Single(await AuditAsync(AuditKinds.ApiKeyCreated));
        Assert.Single(await AuditAsync(AuditKinds.ApiKeyRevoked));
        await AssertNoSecretsAsync([.. SecretsOf(key), Factory.VerifierSecret]);
    }
}
