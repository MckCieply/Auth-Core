using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Auth.Server.Tenancy;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → verify: the active answer, the request's shape, revocation and expiry (criteria 9, 15, 16).</summary>
public sealed class ApiKeyVerifyTests(PostgresFixture postgres, KeyMaterialFixture keys) : ApiKeyTestBase(postgres, keys)
{
    [Fact]
    public async Task An_active_key_gets_its_company_permissions_expiry_and_cache_time()   // criterion 9
    {
        var org = await CreateCompanyAsync();
        var key = await CreateKeyAsync(org, "reports:approve,reports:read");

        using var response = await VerifyKeyAsync(key.Key);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        var body = await JsonAsync(response);
        Assert.True(body["active"]!.GetValue<bool>());
        Assert.Equal(key.Id, body["key_id"]!.GetValue<string>());
        Assert.Equal(org.ToString("D"), body["org_id"]!.GetValue<string>());
        Assert.Equal(["reports:approve", "reports:read"], body["permissions"]!.AsArray().Select(p => p!.GetValue<string>()));
        Assert.Equal(key.Expires, body["expires_at"]!.GetValue<string>());
        Assert.Equal(30, body["cache_for"]!.GetValue<int>());
        Assert.Equal(["active", "cache_for", "expires_at", "key_id", "org_id", "permissions"], body.Select(p => p.Key).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(key.Key[26..], await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Near_its_expiry_the_cache_time_is_the_seconds_left_and_at_least_one()   // criterion 9
    {
        var org = await CreateCompanyAsync();
        // Half seconds, so that the database's microsecond precision cannot move the floor.
        var soon = await InsertKeyAsync(org, Clock.GetUtcNow().AddSeconds(12.5));
        var verySoon = await InsertKeyAsync(org, Clock.GetUtcNow().AddSeconds(1.5));

        using var first = await VerifyKeyAsync(soon.Key);
        using var second = await VerifyKeyAsync(verySoon.Key);

        Assert.Equal(12, (await JsonAsync(first))["cache_for"]!.GetValue<int>());
        Assert.Equal(1, (await JsonAsync(second))["cache_for"]!.GetValue<int>());
    }

    [Fact]
    public async Task A_permission_removed_from_the_manifest_is_dropped_at_once()   // criterion 9
    {
        var org = await CreateCompanyAsync();
        var key = await CreateKeyAsync(org, "reports:approve,reports:read");
        Holder.Set(
            ManifestParser.Parse("permissions: [reports:read]\ndefault_roles:\n  admin: [\"*\"]\napi_keys:\n  enabled: true\n").Manifest!, null);

        using var response = await VerifyKeyAsync(key.Key);

        var body = await JsonAsync(response);
        Assert.True(body["active"]!.GetValue<bool>());
        Assert.Equal(["reports:read"], body["permissions"]!.AsArray().Select(p => p!.GetValue<string>()));

        Holder.Set(ManifestParser.Parse("permissions: [templates:manage]\ndefault_roles:\n  admin: [\"*\"]\napi_keys:\n  enabled: true\n").Manifest!, null);
        using var emptied = await VerifyKeyAsync(key.Key);
        var left = await JsonAsync(emptied);
        Assert.True(left["active"]!.GetValue<bool>());
        Assert.Empty(left["permissions"]!.AsArray());
    }

    [Fact]
    public async Task Revoked_is_refused_at_the_next_verification_and_expired_at_once()   // criterion 16
    {
        var org = await CreateCompanyAsync();
        var key = await CreateKeyAsync(org);
        using (var before = await VerifyKeyAsync(key.Key))
        {
            Assert.True((await JsonAsync(before))["active"]!.GetValue<bool>());
        }

        await OperatorCli.RunAsync(Factory, "revoke-key", "--key", key.Id);
        var expired = await InsertKeyAsync(org, Clock.GetUtcNow().AddSeconds(-1));
        var withinTheMargin = await InsertKeyAsync(org, Clock.GetUtcNow().AddMilliseconds(500));

        foreach (var refused in new[] { key.Key, expired.Key, withinTheMargin.Key })
        {
            using var response = await VerifyKeyAsync(refused);
            Assert.Equal("{\"active\":false}", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task The_key_is_read_from_the_body_only()   // criterion 15
    {
        var org = await CreateCompanyAsync();
        var key = await CreateKeyAsync(org);

        using var inQuery = await VerifyAsync(new { key = "not-a-key" }, path: ApiKeyPaths.Verify + "?key=" + key.Key);
        using var queryOnly = await VerifyAsync(null, path: ApiKeyPaths.Verify + "?key=" + key.Key);

        Assert.Equal("{\"active\":false}", await inQuery.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.BadRequest, queryOnly.StatusCode);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("{\"key\":1}")]
    [InlineData("{\"key\":null}")]
    [InlineData("{\"key\":\"x\",\"client_ip\":1}")]
    [InlineData("{\"key\":\"x\",\"client_ip\":\"\"}")]
    [InlineData("{\"key\":\"x\",\"client_ip\":\"not an address\"}")]
    [InlineData("{\"key\":\"x\",\"client_ip\":\"2001:db8::1%aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\"}")]   // 46 characters
    [InlineData("not json")]
    public async Task A_body_that_is_not_the_contract_is_400_invalid_request(string body)   // spec step 5; criterion 13 (over 45 characters)
    {
        var before = Lookups.Count;

        using var response = await VerifyAsync(body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("{\"error\":\"invalid_request\"}", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(before, Lookups.Count);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    [InlineData("PATCH")]
    public async Task Another_method_is_405_with_allow_post_even_with_a_bad_charset(string method)   // spec step 1
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), ApiKeyPaths.Verify);
        request.Content = new StringContent("{}", System.Text.Encoding.Unicode, "application/json");

        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(["POST"], response.Content.Headers.Allow);
    }

    [Fact]
    public async Task A_body_in_another_charset_is_415()   // spec step 2
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ApiKeyPaths.Verify);
        request.Content = new StringContent("{\"key\":\"x\"}", System.Text.Encoding.Unicode, "application/json");

        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task An_authorization_header_is_ignored()   // spec: no access token
    {
        var org = await CreateCompanyAsync();
        var key = await CreateKeyAsync(org);
        using var request = new HttpRequestMessage(HttpMethod.Post, ApiKeyPaths.Verify);
        request.Headers.Add(ApiKeyPaths.VerifierHeader, Factory.VerifierSecret);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "not-a-token");
        request.Content = System.Net.Http.Json.JsonContent.Create(new { key = key.Key });

        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.True((await JsonAsync(response))["active"]!.GetValue<bool>());
    }
}
