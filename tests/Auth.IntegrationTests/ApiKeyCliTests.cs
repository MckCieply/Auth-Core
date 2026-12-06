using System.Globalization;
using System.Text.RegularExpressions;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Admin;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → Operator CLI: the three commands that succeed (criteria 3, 5, 6, 7).</summary>
public sealed partial class ApiKeyCliTests : AuditTestBase
{
    public ApiKeyCliTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        Factory.WithApiKeys(maxLifetimeDays: 120);
    }

    [GeneratedRegex("^id ([a-z0-9]{16})\\nkey (authcore_[a-z0-9]{16}_[A-Za-z0-9]{43})\\nexpires (\\d{4}-\\d{2}-\\d{2}T\\d{2}:\\d{2}:\\d{2}Z)\\n$")]
    private static partial Regex CreatedOutput();

    private async Task<(string Id, string Key, string Expires)> CreateKeyAsync(Guid org, string permissions = "reports:read,reports:approve", string days = "30")
    {
        var run = await OperatorCli.RunAsync(
            Factory, "create-key", "--org", org.ToString("D"), "--label", "nightly import", "--permissions", permissions, "--days", days);
        Assert.Equal(AdminCli.Done, run.Exit);
        Assert.Equal("", run.Error);
        var match = CreatedOutput().Match(run.Out.Replace("\r\n", "\n", StringComparison.Ordinal));
        Assert.True(match.Success, "unexpected output shape");
        return (match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value);
    }

    private Task<ApiKey> RowAsync(string id) =>
        InDbAsync(db => db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == id, TestContext.Current.CancellationToken));

    [Fact]
    public async Task Create_key_prints_three_lines_and_stores_only_the_hash()   // criterion 3
    {
        var org = await CreateCompanyAsync("Acme");
        var start = DateTimeOffset.UtcNow;

        var (id, key, expires) = await CreateKeyAsync(org);
        var end = DateTimeOffset.UtcNow;

        Assert.True(ApiKeyFormat.TryParse(key, out var parsed));
        Assert.Equal(id, parsed);
        var row = await RowAsync(id);
        Assert.Equal(org, row.CompanyId);
        Assert.Equal("nightly import", row.Label);
        Assert.Equal(["reports:read", "reports:approve"], row.Permissions);
        Assert.Equal(ApiKeyFormat.Hash(key), row.SecretHash);
        Assert.Equal(ApiKey.ViaCli, row.CreatedVia);   // spec 0021
        Assert.Null(row.CreatedBy);
        Assert.Null(row.RevokedAt);
        Assert.Null(row.ExpiryRecordedAt);
        // A container's wall clock can step back during the test, and the CLI truncates to the second: a window of 2 s on both sides.
        var earliest = start.AddSeconds(-2);
        var latest = end.AddSeconds(2);
        Assert.InRange(row.CreatedAt, earliest, latest);
        Assert.Equal(row.CreatedAt.AddDays(30), row.ExpiresAt);
        Assert.Equal(ApiKeyFormat.Timestamp(row.ExpiresAt), expires);
        Assert.Equal(0, row.CreatedAt.Millisecond);
        // Parsed independently of ApiKeyFormat.Timestamp, so a formatter that printed a shifted time would still fail here.
        var printed = DateTimeOffset.ParseExact(
            expires,
            "yyyy-MM-dd'T'HH:mm:ss'Z'",
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        Assert.InRange(printed, earliest.AddDays(30), latest.AddDays(30));

        var created = await SingleAsync(AuditKinds.ApiKeyCreated);
        Assert.Equal(org, created.OrgId);
        Assert.Equal("Acme", created.OrgName);
        Assert.Null(created.TargetId);
        Assert.Equal(id, AuditApi.Text(created, "key_id"));
        Assert.Equal("nightly import", AuditApi.Text(created, "label"));
        Assert.Equal("[\"reports:read\",\"reports:approve\"]", AuditApi.Raw(created, "permissions"));
        Assert.Equal(expires, AuditApi.Text(created, "expires_at"));
        Assert.Equal("cli", AuditApi.Text(created, "via"));
        Assert.Equal(["expires_at", "key_id", "label", "permissions", "via"], AuditApi.DetailNames(created));
        await AssertNoSecretsAsync(key, key[26..], Convert.ToHexString(row.SecretHash), Convert.ToHexString(row.SecretHash).ToLowerInvariant(), Convert.ToBase64String(row.SecretHash));
    }

    [Fact]
    public async Task The_row_and_its_audit_row_are_one_transaction()   // criterion 3
    {
        var org = await CreateCompanyAsync();
        // The audit table refuses the row: the key row must not stay either.
        await InDbAsync(db => db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE audit_events ADD CONSTRAINT no_api_key_rows CHECK (kind <> 'api_key.created')", TestContext.Current.CancellationToken));
        try
        {
            var run = await OperatorCli.RunAsync(
                Factory, "create-key", "--org", org.ToString("D"), "--label", "x", "--permissions", "reports:read", "--days", "1");

            Assert.Equal(AdminCli.Failed, run.Exit);
            Assert.Equal("", run.Out);
            Assert.Equal(0, await InDbAsync(db => db.ApiKeys.CountAsync(TestContext.Current.CancellationToken)));
        }
        finally
        {
            await InDbAsync(db => db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE audit_events DROP CONSTRAINT no_api_key_rows", TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task Fifty_keys_share_no_id_and_no_secret()   // criterion 5
    {
        var org = await CreateCompanyAsync();
        var made = new List<(string Id, string Key, string Expires)>();
        for (var i = 0; i < 50; i++)
        {
            made.Add(await CreateKeyAsync(org, "reports:read", "1"));
        }

        Assert.Equal(50, made.Select(k => k.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(50, made.Select(k => k.Key[26..]).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task Revoke_key_revokes_once_and_prints_already_revoked_after()   // criterion 6
    {
        var org = await CreateCompanyAsync("Acme");
        var (id, _, _) = await CreateKeyAsync(org);

        var first = await OperatorCli.RunAsync(Factory, "revoke-key", "--key", id);
        var second = await OperatorCli.RunAsync(Factory, "revoke-key", "--key", id);

        Assert.Equal((AdminCli.Done, "revoked " + id), (first.Exit, first.Out.TrimEnd()));
        Assert.Equal((AdminCli.Done, "already revoked " + id), (second.Exit, second.Out.TrimEnd()));
        Assert.NotNull((await RowAsync(id)).RevokedAt);
        var revoked = await SingleAsync(AuditKinds.ApiKeyRevoked);
        Assert.Equal(org, revoked.OrgId);
        Assert.Equal("Acme", revoked.OrgName);
        Assert.Equal(id, AuditApi.Text(revoked, "key_id"));
        Assert.Equal("cli", AuditApi.Text(revoked, "via"));
        Assert.Equal(["key_id", "via"], AuditApi.DetailNames(revoked));
    }

    [Fact]
    public async Task An_expired_key_can_be_revoked()   // spec 0020 → revoke-key
    {
        var org = await CreateCompanyAsync();
        var row = ApiKeyRows.Make(org, expiresAt: DateTimeOffset.UtcNow.AddDays(-1));
        await InDbAsync(async db =>
        {
            db.ApiKeys.Add(row);
            return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });

        var run = await OperatorCli.RunAsync(Factory, "revoke-key", "--key", row.Id);

        Assert.Equal("revoked " + row.Id, run.Out.TrimEnd());
        Assert.Single(await AuditAsync(AuditKinds.ApiKeyRevoked));
    }

    [Fact]
    public async Task List_keys_lists_newest_first_with_their_state_and_never_the_key()   // criterion 7
    {
        var org = await CreateCompanyAsync();
        var other = await CreateCompanyAsync("Globex");
        var old = ApiKeyRows.Make(org, ["reports:read"], DateTimeOffset.UtcNow.AddDays(-2));   // expired
        old.RevokedAt = DateTimeOffset.UtcNow.AddDays(-3);                                       // and revoked: revoked wins
        var expired = ApiKeyRows.Make(org, ["reports:approve"], DateTimeOffset.UtcNow.AddDays(-1));
        await InDbAsync(async db =>
        {
            db.ApiKeys.Add(new ApiKey
            {
                Id = old.Id, CompanyId = org, Label = "old", Permissions = old.Permissions, SecretHash = old.SecretHash,
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-10), ExpiresAt = old.ExpiresAt, RevokedAt = old.RevokedAt, CreatedVia = ApiKey.ViaCli,
            });
            db.ApiKeys.Add(new ApiKey
            {
                Id = expired.Id, CompanyId = org, Label = "expired", Permissions = expired.Permissions, SecretHash = expired.SecretHash,
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-5), ExpiresAt = expired.ExpiresAt, CreatedVia = ApiKey.ViaCli,
            });
            db.ApiKeys.Add(ApiKeyRows.Make(other));
            return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });
        var (id, key, expires) = await CreateKeyAsync(org);

        var run = await OperatorCli.RunAsync(Factory, "list-keys", "--org", org.ToString("D"));

        Assert.Equal(AdminCli.Done, run.Exit);
        Assert.Equal(
            [
                $"{id}\tnightly import\treports:read,reports:approve\t{expires}\tactive",
                $"{expired.Id}\texpired\treports:approve\t{ApiKeyFormat.Timestamp(expired.ExpiresAt)}\texpired",
                $"{old.Id}\told\treports:read\t{ApiKeyFormat.Timestamp(old.ExpiresAt)}\trevoked",
            ],
            run.Out.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n').Split('\n'));
        Assert.DoesNotContain(key[26..], run.Out, StringComparison.Ordinal);
        var hash = (await RowAsync(id)).SecretHash;
        Assert.DoesNotContain(Convert.ToHexString(hash), run.Out, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Convert.ToBase64String(hash), run.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Revoke_and_list_work_with_the_feature_off()   // criteria 6 and 7
    {
        var org = await CreateCompanyAsync();
        var (id, _, _) = await CreateKeyAsync(org);
        Factory.WithManifest(AuthAppFactory.DefaultManifest);   // the CLI reads the file at each run

        var list = await OperatorCli.RunAsync(Factory, "list-keys", "--org", org.ToString("D"));
        var revoke = await OperatorCli.RunAsync(Factory, "revoke-key", "--key", id);

        Assert.Equal(AdminCli.Done, list.Exit);
        Assert.StartsWith(id + "\t", list.Out, StringComparison.Ordinal);
        Assert.Equal((AdminCli.Done, "revoked " + id), (revoke.Exit, revoke.Out.TrimEnd()));
    }

    [Fact]
    public async Task An_unknown_id_or_a_whole_key_is_not_found_and_not_echoed()   // criterion 6
    {
        var org = await CreateCompanyAsync();
        var (_, key, _) = await CreateKeyAsync(org);

        var unknown = await OperatorCli.RunAsync(Factory, "revoke-key", "--key", ApiKeyFormat.NewKey().Id);
        var whole = await OperatorCli.RunAsync(Factory, "revoke-key", "--key", key);

        Assert.Equal((AdminCli.Refused, "error: not_found"), (unknown.Exit, unknown.Error.TrimEnd()));
        Assert.Equal(
            (AdminCli.Refused, "error: not_found\nhint: that is a whole key, not its id: pass the 16 characters after authcore_"),
            (whole.Exit, whole.Error.ReplaceLineEndings("\n").TrimEnd()));
        Assert.DoesNotContain(key[26..], whole.Out + whole.Error, StringComparison.Ordinal);
        Assert.Empty(await AuditAsync(AuditKinds.ApiKeyRevoked));
    }

    [Fact]
    public async Task An_id_of_the_right_length_with_a_foreign_character_is_refused_like_an_unknown_id_and_not_echoed()
    {
        const string Malformed = "ABCD-efgh_1234!?";   // 16 characters, none of them in [a-z0-9]
        Assert.Equal(ApiKeyFormat.IdLength, Malformed.Length);

        var unknown = await OperatorCli.RunAsync(Factory, "revoke-key", "--key", ApiKeyFormat.NewKey().Id);
        var malformed = await OperatorCli.RunAsync(Factory, "revoke-key", "--key", Malformed);

        Assert.Equal((AdminCli.Refused, "error: not_found"), (malformed.Exit, malformed.Error.TrimEnd()));
        Assert.Equal((unknown.Exit, unknown.Out, unknown.Error), (malformed.Exit, malformed.Out, malformed.Error));
        Assert.DoesNotContain(Malformed, malformed.Out + malformed.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_keys_of_an_unknown_company_or_a_personal_space_is_not_found()   // criterion 7
    {
        var (_, personal) = await CreatePrivateAccountAsync("private@example.com");   // its personal space

        foreach (var org in new[] { Guid.NewGuid().ToString("D"), personal.ToString("D"), "not-a-guid" })
        {
            var run = await OperatorCli.RunAsync(Factory, "list-keys", "--org", org);
            Assert.Equal((AdminCli.Refused, "error: not_found"), (run.Exit, run.Error.TrimEnd()));
        }
    }
}
