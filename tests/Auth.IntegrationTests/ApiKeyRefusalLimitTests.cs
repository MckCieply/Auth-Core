using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → verify step 6 and Limits: the refusal limit per end-client partition (criterion 13).</summary>
public sealed class ApiKeyRefusalLimitTests(PostgresFixture postgres, KeyMaterialFixture keys) : ApiKeyTestBase(postgres, keys)
{
    private static string WrongKey() => ApiKeyFormat.NewKey().Key;

    private async Task<HttpStatusCode> StatusAsync(string key, string? clientIp = EndClient)
    {
        using var response = await VerifyKeyAsync(key, clientIp);
        return response.StatusCode;
    }

    [Fact]
    public async Task The_eleventh_refusal_and_everything_after_it_is_429_without_a_lookup()
    {
        var valid = await CreateKeyAsync(await CreateCompanyAsync());
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(WrongKey()));
        }

        using var limited = await VerifyKeyAsync(WrongKey());
        using var validLimited = await VerifyKeyAsync(valid.Key);
        using var otherClient = await VerifyKeyAsync(valid.Key, "203.0.113.21");

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal(60, (int)limited.Headers.RetryAfter!.Delta!.Value.TotalSeconds);
        Assert.Equal("too_many_requests", (await JsonAsync(limited))["error"]!.GetValue<string>());
        Assert.Equal(60, (await JsonAsync(limited))["retry_after_seconds"]!.GetValue<int>());
        Assert.Equal(HttpStatusCode.TooManyRequests, validLimited.StatusCode);
        Assert.True((await JsonAsync(otherClient))["active"]!.GetValue<bool>());
        Assert.Equal(11, Lookups.Count);   // ten refusals and the other client's success

        var hit = await SingleAsync(AuditKinds.RateLimitHit);
        Assert.Equal(ApiKeyEndpoints.RefusalLimitPolicy, AuditApi.Text(hit, "policy"));
        Assert.Equal("10", AuditApi.Text(hit, "limit"));
        Assert.Equal(EndClient, hit.ClientIp);
        Assert.Equal(10, (await AuditAsync(AuditKinds.ApiKeyVerificationRefused)).Count);
    }

    [Fact]
    public async Task The_window_frees_the_end_client_after_a_minute()
    {
        for (var i = 0; i < 10; i++)
        {
            await StatusAsync(WrongKey());
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await StatusAsync(WrongKey()));
        Clock.Advance(TimeSpan.FromSeconds(60));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(WrongKey()));
    }

    [Fact]
    public async Task Successes_do_not_count()
    {
        var valid = await CreateKeyAsync(await CreateCompanyAsync());
        for (var i = 0; i < 50; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(valid.Key));
        }

        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(WrongKey()));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await StatusAsync(WrongKey()));
    }

    [Fact]
    public async Task A_thousand_wrong_keys_from_one_address_give_ten_lookups()
    {
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 1000; i++)
        {
            statuses.Add(await StatusAsync(WrongKey()));
        }

        Assert.Equal(10, statuses.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(990, statuses.Count(s => s == HttpStatusCode.TooManyRequests));
        Assert.Equal(10, Lookups.Count);
        Assert.Single(await AuditAsync(AuditKinds.RateLimitHit));   // deduped: one a minute
    }

    [Fact]
    public async Task Two_hundred_concurrent_wrong_keys_from_one_address_give_at_most_ten_lookups()
    {
        var statuses = await Task.WhenAll(Enumerable.Range(0, 200).Select(_ => StatusAsync(WrongKey())));

        Assert.Equal(10, statuses.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(190, statuses.Count(s => s == HttpStatusCode.TooManyRequests));
        Assert.InRange(Lookups.Count, 0, 10);
    }

    [Fact]
    public async Task A_mapped_address_counts_as_its_IPv4_address()
    {
        for (var i = 0; i < 5; i++)
        {
            await StatusAsync(WrongKey(), "::ffff:203.0.113.30");
            await StatusAsync(WrongKey(), "203.0.113.30");
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await StatusAsync(WrongKey(), "203.0.113.30"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await StatusAsync(WrongKey(), "::ffff:203.0.113.30"));
        Assert.All(await AuditAsync(AuditKinds.ApiKeyVerificationRefused), row => Assert.Equal("203.0.113.30", row.ClientIp));
    }

    [Fact]
    public async Task A_zone_is_dropped_and_an_IPv6_address_counts_as_its_64()
    {
        for (var i = 0; i < 5; i++)
        {
            await StatusAsync(WrongKey(), "2001:db8:0:1::1%eth0");
            await StatusAsync(WrongKey(), "2001:db8:0:1::2");
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await StatusAsync(WrongKey(), "2001:db8:0:1:ffff::3"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(WrongKey(), "2001:db8:0:2::1"));
        Assert.Contains(await AuditAsync(AuditKinds.ApiKeyVerificationRefused), row => row.ClientIp == "2001:db8:0:1::1");
    }

    [Fact]
    public async Task Without_client_ip_the_caller_is_the_end_client()
    {
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(WrongKey(), clientIp: null));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await StatusAsync(WrongKey(), clientIp: null));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(WrongKey(), EndClient));
    }
}
