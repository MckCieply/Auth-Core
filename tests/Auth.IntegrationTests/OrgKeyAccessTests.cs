using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.RateLimiting;
using Auth.Server.Tenancy;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0021, criterion 6: the permission check of the company API on the three endpoints, before anything else (a malformed id
/// included), and the per-address <c>general</c> policy. The host's General permit is 30, more than any other test here sends.
/// </summary>
public sealed class OrgKeyAccessTests : OrgKeyTestBase
{
    private const int GeneralLimit = 30;

    public OrgKeyAccessTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        Factory.WithSetting(RateLimitSettings.EnabledKey, "true")
            .WithSetting(RateLimitSettings.PermitKey(RatePolicy.General), GeneralLimit.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The three endpoints, the revocation with a well-formed id and with a malformed one.</summary>
    private static readonly (HttpMethod Method, string Path)[] Endpoints =
    [
        (HttpMethod.Get, KeysPath),
        (HttpMethod.Post, KeysPath),
        (HttpMethod.Delete, KeysPath + "/abcdefghijklmnop"),
        (HttpMethod.Delete, KeysPath + "/not-an-id"),
    ];

    private async Task AssertEveryEndpointAsync(SessionApi.Session session, HttpStatusCode status, string code)
    {
        foreach (var (method, path) in Endpoints)
        {
            using var response = await KeysAsync(method, path, session, method == HttpMethod.Post ? Body() : null);
            await TenancyApi.AssertErrorAsync(response, status, code);
            Assert.True(response.Headers.CacheControl?.NoStore, $"{method} {path}: no Cache-Control: no-store");
            Assert.Contains("no-cache", response.Headers.Pragma.Select(p => p.Name));
        }
    }

    private static void AssertNoStore(HttpResponseMessage response)
    {
        Assert.True(response.Headers.CacheControl?.NoStore, $"{(int)response.StatusCode} without Cache-Control: no-store");
        Assert.Contains("no-cache", response.Headers.Pragma.Select(p => p.Name));
    }

    private async Task<HttpResponseMessage> SendBearerAsync(HttpMethod method, string path, string? bearer)
    {
        using var request = new HttpRequestMessage(method, path);
        if (bearer is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        if (method == HttpMethod.Post)
        {
            request.Content = JsonContent.Create(Body());
        }

        return await Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task AssertLimitedAsync(HttpResponseMessage limited)
    {
        // The 429 of the per-address limiter also carries retry_after_seconds (TooManyRequestsResult), the same number as the header.
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        using var body = System.Text.Json.JsonDocument.Parse(await limited.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(TenancyErrors.TooManyRequests, body.RootElement.GetProperty("error").GetString());
        Assert.NotNull(limited.Headers.RetryAfter?.Delta);
        Assert.Equal((int)limited.Headers.RetryAfter.Delta.Value.TotalSeconds, body.RootElement.GetProperty("retry_after_seconds").GetInt32());
        AssertNoStore(limited);
    }

    [Fact]
    public async Task Without_a_token_and_with_a_key_it_is_401()
    {
        var (company, _, _) = await AdminAsync();
        var key = await CreateKeyAsync(company);

        foreach (var (method, path) in Endpoints)
        {
            foreach (var bearer in new[] { null, key.Key })
            {
                using var response = await SendBearerAsync(method, path, bearer);
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                AssertNoStore(response);
            }

            // Criterion 14: an active key gets the 401 of a malformed bearer token, byte for byte (status, headers, body).
            using var withKey = await SendBearerAsync(method, path, key.Key);
            using var malformed = await SendBearerAsync(method, path, "not-a-token");
            Assert.Equal(await ResponseFingerprint.OfAsync(malformed), await ResponseFingerprint.OfAsync(withKey));
        }
    }

    [Fact]
    public async Task A_personal_space_is_forbidden()
    {
        await CreatePrivateAccountAsync("solo@private.test");
        var session = await SessionApi.LoginAsync(Client, "solo@private.test", UserPassword);

        await AssertEveryEndpointAsync(session, HttpStatusCode.Forbidden, TenancyErrors.Forbidden);
    }

    [Fact]
    public async Task A_member_without_keys_manage_is_forbidden_even_for_a_malformed_id()
    {
        var company = await CreateCompanyAsync();
        var (_, _, session) = await MemberAsync(company, "reader@acme.test", "reports:read", "roles:manage");

        await AssertEveryEndpointAsync(session, HttpStatusCode.Forbidden, TenancyErrors.Forbidden);
    }

    [Fact]
    public async Task A_token_that_claims_keys_manage_the_role_lost_is_permissions_changed()
    {
        var company = await CreateCompanyAsync();
        var (_, role, session) = await MemberAsync(company, "keys@acme.test", PermissionCatalog.KeysManage, "reports:read");
        await SetRolePermissionsAsync(role, "reports:read");

        await AssertEveryEndpointAsync(session, HttpStatusCode.Forbidden, TenancyErrors.PermissionsChanged);
    }

    [Fact]
    public async Task Over_the_general_limit_it_is_429_with_retry_after()
    {
        var (_, _, session) = await AdminAsync();

        HttpResponseMessage? limited = null;
        for (var i = 0; i <= GeneralLimit && limited is null; i++)
        {
            var response = await KeysAsync(HttpMethod.Get, KeysPath, session);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                limited = response;
            }
            else
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                response.Dispose();
            }
        }

        Assert.NotNull(limited);
        using (limited)
        {
            await AssertLimitedAsync(limited);
        }

        // The policy is the address's, not the endpoint's: the other two endpoints are limited in the same window.
        foreach (var (method, path) in new[] { (HttpMethod.Post, KeysPath), (HttpMethod.Delete, KeysPath + "/abcdefghijklmnop") })
        {
            using var other = await KeysAsync(method, path, session, method == HttpMethod.Post ? Body() : null);
            await AssertLimitedAsync(other);
        }
    }
}
