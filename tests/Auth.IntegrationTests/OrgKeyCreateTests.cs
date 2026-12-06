using System.Net;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0021 → Creating a key (criteria 3, 7 and 8).</summary>
public sealed class OrgKeyCreateTests(PostgresFixture postgres, KeyMaterialFixture keys) : OrgKeyTestBase(postgres, keys)
{
    // A backslash, written as a number so that no escape of this file is read as one.
    private static readonly string LoneSurrogate = (char)92 + "ud800";

    private static string Json(string label, string permissions, string days) =>
        "{\"label\":" + label + ",\"permissions\":" + permissions + ",\"days\":" + days + "}";

    /// <summary>Every refusal of criterion 8 with its code (<c>ApiKeyAuditTests</c> and <c>ApiKeyLogTests</c> send them too).</summary>
    internal static readonly (string Body, string Code)[] RefusedBodies =
    [
        // invalid_request: the shape
        ("[]", TenancyErrors.InvalidRequest),
        ("\"key\"", TenancyErrors.InvalidRequest),
        ("{}", TenancyErrors.InvalidRequest),
        ("{\"permissions\":[\"reports:read\"],\"days\":7}", TenancyErrors.InvalidRequest),
        ("{\"label\":\"a\",\"days\":7}", TenancyErrors.InvalidRequest),
        ("{\"label\":\"a\",\"permissions\":[\"reports:read\"]}", TenancyErrors.InvalidRequest),
        (Json("5", "[\"reports:read\"]", "7"), TenancyErrors.InvalidRequest),
        (Json("null", "[\"reports:read\"]", "7"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[\"reports:read\"]", "\"7\""), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[\"reports:read\"]", "7.5"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[\"reports:read\"]", "7.0"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[\"reports:read\"]", "7e0"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[\"reports:read\"]", "7E0"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[\"reports:read\"]", "null"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[\"reports:read\"]", "true"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[\"reports:read\"]", "{}"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[\"reports:read\"]", "[7]"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "null", "7"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "\"reports:read\"", "7"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[1]", "7"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[null]", "7"), TenancyErrors.InvalidRequest),
        (Json("\"" + LoneSurrogate + "\"", "[\"reports:read\"]", "7"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[\"" + LoneSurrogate + "\"]", "7"), TenancyErrors.InvalidRequest),
        // invalid_label
        (Json("\"\"", "[\"reports:read\"]", "7"), ApiKeyErrors.InvalidLabel),
        (Json("\"" + new string('x', 101) + "\"", "[\"reports:read\"]", "7"), ApiKeyErrors.InvalidLabel),
        (Json("\"build \"", "[\"reports:read\"]", "7"), ApiKeyErrors.InvalidLabel),
        // invalid_permissions
        (Json("\"a\"", "[]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"\"]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"reports:read\",\"reports:read\"]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"reports:unknown\"]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"Reports:Read\"]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"*\"]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"members:manage\"]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"roles:manage\"]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"org:manage\"]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"org:delete\"]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"keys:manage\"]", "7"), ApiKeyErrors.InvalidPermissions),   // criterion 3
        // invalid_lifetime
        (Json("\"a\"", "[\"reports:read\"]", "0"), ApiKeyErrors.InvalidLifetime),
        (Json("\"a\"", "[\"reports:read\"]", "-0"), ApiKeyErrors.InvalidLifetime),
        (Json("\"a\"", "[\"reports:read\"]", "-1"), ApiKeyErrors.InvalidLifetime),
        (Json("\"a\"", "[\"reports:read\"]", "91"), ApiKeyErrors.InvalidLifetime),
        (Json("\"a\"", "[\"reports:read\"]", "99999999999999999999"), ApiKeyErrors.InvalidLifetime),
    ];

    public static TheoryData<string, string> Refused()
    {
        var data = new TheoryData<string, string>();
        foreach (var (body, code) in RefusedBodies)
        {
            data.Add(body, code);
        }

        return data;
    }

    [Fact]
    public async Task A_created_key_is_shown_once_stored_as_its_hash_and_audited()
    {
        var (company, adminId, session) = await AdminAsync();

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session, Body("build server", ["reports:read", "reports:approve"], 7));
        var created = await TenancyApi.ReadCreatedAsync(response);

        Assert.Equal(["created_at", "expires_at", "id", "key", "label", "permissions"], created.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        var id = created.GetProperty("id").GetString()!;
        var key = created.GetProperty("key").GetString()!;
        Assert.Matches("^authcore_[a-z0-9]{16}_[A-Za-z0-9]{43}$", key);
        Assert.StartsWith(ApiKeyFormat.Prefix + id + "_", key, StringComparison.Ordinal);
        Assert.Equal("build server", created.GetProperty("label").GetString());
        Assert.Equal(["reports:read", "reports:approve"], Strings(created.GetProperty("permissions")));

        var row = await RowAsync(id);
        Assert.Equal(company, row.CompanyId);
        Assert.Equal(ApiKeyFormat.Hash(key), row.SecretHash);
        Assert.Equal(adminId, row.CreatedBy);
        Assert.Equal("api", row.CreatedVia);
        Assert.Equal(["reports:read", "reports:approve"], row.Permissions);
        Assert.Equal(0, row.CreatedAt.Ticks % TimeSpan.TicksPerSecond);
        Assert.Equal(row.CreatedAt.AddDays(7), row.ExpiresAt);
        Assert.Equal(ApiKeyFormat.Timestamp(row.CreatedAt), created.GetProperty("created_at").GetString());
        Assert.Equal(ApiKeyFormat.Timestamp(row.ExpiresAt), created.GetProperty("expires_at").GetString());

        var audit = await SingleAsync(AuditKinds.ApiKeyCreated);
        Assert.Equal(adminId, audit.ActorUserId);
        Assert.Equal(company, audit.OrgId);
        Assert.Equal(["expires_at", "key_id", "label", "permissions", "via"], AuditApi.DetailNames(audit));
        Assert.Equal(id, AuditApi.Text(audit, "key_id"));
        Assert.Equal("api", AuditApi.Text(audit, "via"));
        Assert.Equal(ApiKeyFormat.Timestamp(row.ExpiresAt), AuditApi.Text(audit, "expires_at"));

        using var verified = await VerifyKeyAsync(key);
        var verification = await JsonAsync(verified);
        Assert.True(verification["active"]!.GetValue<bool>());
        Assert.Equal(["reports:read", "reports:approve"], verification["permissions"]!.AsArray().Select(p => p!.GetValue<string>()));
        Assert.Equal(ApiKeyFormat.Timestamp(row.ExpiresAt), verification["expires_at"]!.GetValue<string>());
        await AssertNoSecretsAsync(SecretsOf(key));
    }

    [Fact]
    public async Task The_row_and_its_audit_row_commit_together()
    {
        var (_, _, session) = await AdminAsync();
        var audits = await InDbAsync(db => db.AuditEvents.CountAsync(TestContext.Current.CancellationToken));   // the sign-in wrote some

        await using var held = await HeldLock.AuditTableAsync(Factory);
        var pending = KeysAsync(HttpMethod.Post, KeysPath, session, Body());
        await HeldLock.WaitForWaitersAsync(Factory, 1, pending);
        Assert.Equal("0 keys, " + audits + " audit rows", await WrittenAsync());   // the key's row waits with its audit row, not committed
        await held.ReleaseAsync();

        using var response = await pending;
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("1 keys, " + (audits + 1) + " audit rows", await WrittenAsync());
    }

    [Theory]
    [MemberData(nameof(Refused))]
    public async Task A_refused_body_writes_nothing(string body, string code)
    {
        var (_, _, session) = await AdminAsync();
        var before = await WrittenAsync();

        using var response = await KeysRawAsync(HttpMethod.Post, KeysPath, session, body);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.BadRequest, code);
        Assert.Equal(before, await WrittenAsync());
    }

    [Fact]
    public async Task Unknown_members_are_ignored()
    {
        var (_, _, session) = await AdminAsync();

        using var response = await KeysRawAsync(
            HttpMethod.Post, KeysPath, session, "{\"label\":\"a\",\"permissions\":[\"reports:read\"],\"days\":7,\"admin\":true}");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task A_duplicate_member_takes_the_last_value()   // Review Focus 2
    {
        var (_, _, session) = await AdminAsync();

        using var response = await KeysRawAsync(
            HttpMethod.Post, KeysPath, session, "{\"label\":\"a\",\"permissions\":[\"reports:read\"],\"days\":30,\"days\":31}");
        var created = await TenancyApi.ReadCreatedAsync(response);

        var row = await RowAsync(created.GetProperty("id").GetString()!);
        Assert.Equal(row.CreatedAt.AddDays(31), row.ExpiresAt);
        Assert.Equal(ApiKeyFormat.Timestamp(row.ExpiresAt), created.GetProperty("expires_at").GetString());
    }

    [Fact]
    public async Task A_label_outside_the_basic_plane_is_kept_as_sent()   // Review Focus 1
    {
        var (_, _, session) = await AdminAsync();
        var face = char.ConvertFromUtf32(0x1F600);

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session, Body("build " + face));

        var created = await TenancyApi.ReadCreatedAsync(response);
        Assert.Equal("build " + face, created.GetProperty("label").GetString());
        Assert.Equal("build " + face, (await RowAsync(created.GetProperty("id").GetString()!)).Label);
    }

    [Fact]
    public void The_text_of_a_created_key_never_holds_the_key()
    {
        var created = new OrgKeyCreated("abcdefghijklmnop", "authcore_abcdefghijklmnop_secretpart", "a", ["reports:read"], "t", "t");

        Assert.DoesNotContain("secretpart", created.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("authcore_", created.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_longest_lifetime_is_the_manifests()
    {
        var (_, _, session) = await AdminAsync();

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session, Body(days: 90));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }
}
