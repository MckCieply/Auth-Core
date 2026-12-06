using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Auth.Infrastructure.Persistence;
using Auth.Server.Admin;
using Auth.Server.ApiKeys;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>Counts the lookups of the key store: the probe of criteria 13 and 17.</summary>
public sealed class LookupProbe
{
    private int _count;

    public int Count => Volatile.Read(ref _count);

    public void Add() => Interlocked.Increment(ref _count);
}

/// <summary>The real store, counted.</summary>
public sealed class CountingApiKeyStore(IApiKeyStore inner, LookupProbe probe) : IApiKeyStore
{
    public Task<StoredKey?> FindAsync(string id, CancellationToken cancellationToken)
    {
        probe.Add();
        return inner.FindAsync(id, cancellationToken);
    }
}

/// <summary>A key the tests made, whole.</summary>
public sealed record TestKey(string Id, string Key, string Expires);

/// <summary>
/// A host with the feature on (spec 0020), the remote-address header of <see cref="AuditTestBase"/>, and a counted key store. Requests to the
/// verification endpoint come from <see cref="BackendAddress"/> and name <see cref="EndClient"/> unless told otherwise.
/// </summary>
public abstract partial class ApiKeyTestBase : AuditTestBase
{
    protected const string BackendAddress = "198.51.100.7";
    protected const string EndClient = "203.0.113.20";

    /// <param name="verifierSecret">Replaces the valid secret <see cref="AuthAppFactory.WithApiKeys"/> sets (the host starts in
    /// <c>InitializeAsync</c>, so a setting must be made here, not in a test).</param>
    protected ApiKeyTestBase(PostgresFixture postgres, KeyMaterialFixture keys, int? maxLifetimeDays = null, string? verifierSecret = null)
        : base(postgres, keys)
    {
        Factory.WithApiKeys(maxLifetimeDays).WithoutHostedService<ApiKeyExpiryService>().WithServices(services => services.AddScoped<IApiKeyStore>(
            provider => new CountingApiKeyStore(new ApiKeyStore(provider.GetRequiredService<AuthDbContext>()), Lookups)));
        if (verifierSecret is not null)
        {
            Factory.WithSetting(ApiKeySettings.VerifierSecretKey, verifierSecret);
        }
    }

    protected LookupProbe Lookups { get; } = new();

    [GeneratedRegex("^id (\\S+)\\nkey (\\S+)\\nexpires (\\S+)\\n$")]
    private static partial Regex Created();

    /// <summary>A key made by the operator's command.</summary>
    protected async Task<TestKey> CreateKeyAsync(Guid org, string permissions = "reports:read", string days = "30")
    {
        var run = await OperatorCli.RunAsync(
            Factory, "create-key", "--org", org.ToString("D"), "--label", "test key", "--permissions", permissions, "--days", days);
        Assert.Equal(AdminCli.Done, run.Exit);
        var match = Created().Match(run.Out.Replace("\r\n", "\n", StringComparison.Ordinal));
        Assert.True(match.Success);
        return new TestKey(match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value);
    }

    /// <summary>
    /// A key written straight to the table, for an expiry the command cannot give. The host's clock is <c>Clock</c> of
    /// <see cref="SessionTestBase"/>, which stands still unless a test moves it: give expiries relative to <c>Clock.GetUtcNow()</c>.
    /// </summary>
    protected async Task<TestKey> InsertKeyAsync(
        Guid org, DateTimeOffset expiresAt, DateTimeOffset? revokedAt = null, string[]? permissions = null)
    {
        var issued = ApiKeyFormat.NewKey();
        await InDbAsync(async db =>
        {
            db.ApiKeys.Add(new ApiKey
            {
                Id = issued.Id,
                CompanyId = org,
                Label = "inserted",
                Permissions = permissions ?? ["reports:read"],
                SecretHash = ApiKeyFormat.Hash(issued.Key),
                CreatedAt = Clock.GetUtcNow().AddDays(-1),
                ExpiresAt = expiresAt,
                CreatedVia = ApiKey.ViaCli,
                RevokedAt = revokedAt,
            });
            return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });
        return new TestKey(issued.Id, issued.Key, ApiKeyFormat.Timestamp(expiresAt));
    }

    /// <summary>
    /// A raw call of the endpoint. <paramref name="verifiers"/>: the values of the verifier header, the right secret once when null.
    /// <paramref name="body"/> is sent as JSON unless it is a string, which is sent as it is.
    /// </summary>
    protected async Task<HttpResponseMessage> VerifyAsync(
        object? body, IReadOnlyList<string>? verifiers = null, string from = BackendAddress, HttpMethod? method = null, string path = ApiKeyPaths.Verify)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Post, path);
        request.Headers.Add(AuthAppFactory.RemoteAddressHeader, from);
        foreach (var value in verifiers ?? [Factory.VerifierSecret])
        {
            request.Headers.TryAddWithoutValidation(ApiKeyPaths.VerifierHeader, value);
        }

        request.Content = body switch
        {
            null => null,
            string text => new StringContent(text, System.Text.Encoding.UTF8, "application/json"),
            _ => JsonContent.Create(body),
        };
        return await Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>A verification of <paramref name="key"/> for <paramref name="clientIp"/> (none when null).</summary>
    protected Task<HttpResponseMessage> VerifyKeyAsync(string key, string? clientIp = EndClient, string from = BackendAddress) =>
        VerifyAsync(clientIp is null ? new { key } : new { key, client_ip = clientIp }, from: from);

    protected static async Task<JsonObject> JsonAsync(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!.AsObject();

    /// <summary>Status, every header but <c>Date</c> with its values, and the body: what criterion 10 compares.</summary>
    protected static Task<string> Fingerprint(HttpResponseMessage response) => ResponseFingerprint.OfAsync(response);
}

/// <summary>Status, every header but <c>Date</c> with its values, and the body (criteria 10, 17 and 19 compare answers by it).</summary>
public static class ResponseFingerprint
{
    public static async Task<string> OfAsync(HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);

        var headers = response.Headers.Concat(response.Content.Headers)
            .Where(h => !h.Key.Equals("Date", StringComparison.OrdinalIgnoreCase))
            .Select(h => h.Key.ToLowerInvariant() + ": " + string.Join(", ", h.Value))
            .Order(StringComparer.Ordinal);
        return (int)response.StatusCode + "\n" + string.Join("\n", headers) + "\n\n"
            + await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }
}
