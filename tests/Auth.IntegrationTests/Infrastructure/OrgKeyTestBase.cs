using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.Server.ApiKeys;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>
/// Spec 0021: a company, its key manager signed in (a sign-in opens the 5-minute window of spec 0012), and the calls of
/// <c>/auth/org/keys</c> with the access token and the refresh cookie, as the browser sends them.
/// </summary>
public abstract class OrgKeyTestBase(PostgresFixture postgres, KeyMaterialFixture keys, int? maxLifetimeDays = null, string? verifierSecret = null)
    : ApiKeyTestBase(postgres, keys, maxLifetimeDays, verifierSecret)
{
    protected const string KeysPath = "/auth/org/keys";
    protected const string AdminEmail = "boss@acme.test";

    /// <summary>A company with a <c>*</c> admin, signed in now.</summary>
    protected async Task<(Guid Company, Guid AdminId, SessionApi.Session Session)> AdminAsync(string name = "Acme", string email = AdminEmail)
    {
        var company = await CreateCompanyAsync(name);
        var admin = await AddMemberAsync(company, email, "admin");
        return (company, admin, await SessionApi.LoginAsync(Client, email, UserPassword));
    }

    /// <summary>A member of <paramref name="company"/> whose own role holds exactly <paramref name="permissions"/>, signed in now.</summary>
    protected async Task<(Guid UserId, Guid RoleId, SessionApi.Session Session)> MemberAsync(Guid company, string email, params string[] permissions)
    {
        var role = await AddRoleAsync(company, "Role " + email, permissions);
        var user = await AddMemberAsync(company, email, "user");
        await SetMemberRoleAsync(user, role);
        return (user, role, await SessionApi.LoginAsync(Client, email, UserPassword));
    }

    protected Task<HttpResponseMessage> KeysAsync(HttpMethod method, string path, SessionApi.Session session, object? body = null) =>
        Client.SendAsync(
            SettingsApi.Request(method, path, session.AccessToken, session.RefreshToken, content: body is null ? null : JsonContent.Create(body)),
            TestContext.Current.CancellationToken);

    /// <summary>A body sent as it is, with the content type given.</summary>
    protected Task<HttpResponseMessage> KeysRawAsync(
        HttpMethod method, string path, SessionApi.Session session, string body, string contentType = "application/json")
    {
        var content = new StringContent(body, Encoding.UTF8);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        return Client.SendAsync(
            SettingsApi.Request(method, path, session.AccessToken, session.RefreshToken, content: content), TestContext.Current.CancellationToken);
    }

    protected static object Body(string label = "build server", string[]? permissions = null, int days = 30) =>
        new { label, permissions = permissions ?? ["reports:read"], days };

    /// <summary>Creates a key through the API and returns the <c>201</c> body.</summary>
    protected async Task<JsonElement> CreatedAsync(SessionApi.Session session, object? body = null)
    {
        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session, body ?? Body());
        return await TenancyApi.ReadCreatedAsync(response);
    }

    protected async Task<JsonElement> ListAsync(SessionApi.Session session)
    {
        using var response = await KeysAsync(HttpMethod.Get, KeysPath, session);
        return await TenancyApi.ReadOkAsync(response);
    }

    /// <summary>The rows of the key and audit tables, as one string, to show that a refusal wrote nothing.</summary>
    protected Task<string> WrittenAsync() =>
        InDbAsync(async db => (await db.ApiKeys.CountAsync(TestContext.Current.CancellationToken)) + " keys, "
            + (await db.AuditEvents.CountAsync(TestContext.Current.CancellationToken)) + " audit rows");

    protected Task<ApiKey> RowAsync(string id) =>
        InDbAsync(db => db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == id, TestContext.Current.CancellationToken));

    /// <summary>
    /// <paramref name="count"/> keys written straight to the table, each one second older than the one before, starting
    /// <paramref name="newestAgo"/> before now: <c>active</c>, <c>expired</c> or <c>revoked</c>. Returns their ids, newest first.
    /// </summary>
    protected async Task<List<string>> InsertKeysAsync(
        Guid company, int count, string state, string via = ApiKey.ViaCli, Guid? createdBy = null, TimeSpan? newestAgo = null,
        string[]? permissions = null)
    {
        var now = Clock.GetUtcNow();
        var newest = now - (newestAgo ?? TimeSpan.FromHours(1));
        newest = new DateTimeOffset(newest.Ticks - (newest.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
        var ids = new List<string>();
        await InDbAsync(async db =>
        {
            for (var i = 0; i < count; i++)
            {
                var issued = ApiKeyFormat.NewKey();
                var createdAt = newest.AddSeconds(-i);
                db.ApiKeys.Add(new ApiKey
                {
                    Id = issued.Id,
                    CompanyId = company,
                    Label = state + " " + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Permissions = permissions ?? ["reports:read"],
                    SecretHash = ApiKeyFormat.Hash(issued.Key),
                    CreatedAt = createdAt,
                    ExpiresAt = state == ApiKeyCommands.Expired ? now.AddMinutes(-1) : now.AddDays(30),
                    RevokedAt = state == ApiKeyCommands.Revoked ? now.AddMinutes(-1) : null,
                    CreatedVia = via,
                    CreatedBy = createdBy,
                });
                ids.Add(issued.Id);
            }

            return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });
        return ids;
    }

    /// <summary>What must never appear in an answer or a log: the key, its secret part, and its hash in hex and base64.</summary>
    protected static string[] SecretsOf(string key)
    {
        var hash = ApiKeyFormat.Hash(key);
        return [key, key[(ApiKeyFormat.Prefix.Length + ApiKeyFormat.IdLength + 1)..], Convert.ToHexString(hash), Convert.ToHexStringLower(hash), Convert.ToBase64String(hash)];
    }

    protected static string[] Strings(JsonElement array) => [.. array.EnumerateArray().Select(e => e.GetString()!)];
}
