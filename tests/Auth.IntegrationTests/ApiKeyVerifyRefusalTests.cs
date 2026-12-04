using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → verify step 7 and Audit: one answer for every reason, a row with its reason (criterion 10).</summary>
public sealed class ApiKeyVerifyRefusalTests(PostgresFixture postgres, KeyMaterialFixture keys) : ApiKeyTestBase(postgres, keys)
{
    [Fact]
    public async Task Every_reason_gets_the_same_bytes_and_a_row_with_its_reason()
    {
        var org = await CreateCompanyAsync("Acme");
        var doomed = await CreateCompanyAsync("Gone");
        var good = await CreateKeyAsync(org);
        var revoked = await CreateKeyAsync(org);
        await OperatorCli.RunAsync(Factory, "revoke-key", "--key", revoked.Id);
        var expired = await InsertKeyAsync(org, Clock.GetUtcNow().AddDays(-1));
        var ofDeleted = await CreateKeyAsync(doomed);
        await InDbAsync(db => db.Companies.Where(c => c.Id == doomed).ExecuteDeleteAsync(TestContext.Current.CancellationToken));
        var unknown = ApiKeyFormat.NewKey().Key;
        var wrongSecret = good.Key[..26] + ApiKeyFormat.NewKey().Key[26..];
        var cases = new (string Key, string Reason, string? KeyId)[]
        {
            ("authcore_not_a_key", RefusalReasons.Malformed, null),
            (unknown, RefusalReasons.Unknown, null),
            (wrongSecret, RefusalReasons.WrongSecret, good.Id),
            (revoked.Key, RefusalReasons.Revoked, revoked.Id),
            (expired.Key, RefusalReasons.Expired, expired.Id),
            (ofDeleted.Key, RefusalReasons.Unknown, null),
        };

        var fingerprints = new List<string>();
        foreach (var (key, _, _) in cases)
        {
            using var response = await VerifyKeyAsync(key);
            fingerprints.Add(await Fingerprint(response));
        }

        Assert.Single(fingerprints.Distinct(StringComparer.Ordinal));
        Assert.EndsWith("\n\n{\"active\":false}", fingerprints[0], StringComparison.Ordinal);
        var rows = await AuditAsync(AuditKinds.ApiKeyVerificationRefused);
        Assert.Equal(cases.Length, rows.Count);

        // The rows share one instant (the host's clock stands still), so they are compared as a sorted list, not by position.
        var expected = cases.Select(c => (c.Reason, c.KeyId, c.KeyId is null ? (Guid?)null : org)).Order().ToList();
        var actual = rows.Select(r => (AuditApi.Text(r, "reason")!, AuditApi.Text(r, "key_id"), r.OrgId)).Order().ToList();
        Assert.Equal(expected, actual);
        Assert.All(rows, row =>
        {
            Assert.Equal(EndClient, row.ClientIp);
            Assert.Equal(BackendAddress, AuditApi.Text(row, "caller_ip"));
            Assert.Null(row.TargetId);
            Assert.Equal(
                AuditApi.Text(row, "key_id") is null ? ["caller_ip", "reason"] : ["caller_ip", "key_id", "reason"],
                AuditApi.DetailNames(row));
        });

        Assert.Equal(cases.Length, Lookups.Count);   // one lookup each, the malformed key included
    }

    [Fact]
    public async Task Without_client_ip_the_end_client_is_the_caller()
    {
        using var response = await VerifyKeyAsync(ApiKeyFormat.NewKey().Key, clientIp: null);

        var row = await SingleAsync(AuditKinds.ApiKeyVerificationRefused);
        Assert.Equal(BackendAddress, row.ClientIp);
        Assert.Equal(BackendAddress, AuditApi.Text(row, "caller_ip"));
    }

    [Fact]
    public async Task An_active_key_writes_no_row()
    {
        var key = await CreateKeyAsync(await CreateCompanyAsync());

        using var response = await VerifyKeyAsync(key.Key);

        Assert.Empty(await AuditAsync(AuditKinds.ApiKeyVerificationRefused));
    }
}
