using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → verify steps 3 and 4 (criteria 2 and 12).</summary>
public sealed class ApiKeyVerifierHeaderTests(PostgresFixture postgres, KeyMaterialFixture keys) : ApiKeyTestBase(postgres, keys)
{
    private static readonly string[] WrongSecret = ["wrong"];
    private static readonly string[] BlankSecret = [""];

    public static TheoryData<string[]> WrongHeaders() => new()
    {
        Array.Empty<string>(),
        WrongSecret,
        BlankSecret,
    };

    [Theory]
    [MemberData(nameof(WrongHeaders))]
    public async Task A_missing_or_wrong_secret_is_401_before_the_body_is_read(string[] headers)
    {
        using var response = await VerifyAsync("not json at all", headers);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("{\"error\":\"invalid_verifier\"}", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, Lookups.Count);
    }

    [Fact]
    public async Task The_secret_twice_is_401_too()
    {
        using var response = await VerifyAsync(new { key = "x" }, [Factory.VerifierSecret, Factory.VerifierSecret]);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_eleventh_wrong_secret_is_429_while_the_right_one_still_works()   // criterion 12
    {
        var key = await CreateKeyAsync(await CreateCompanyAsync());
        for (var i = 0; i < 10; i++)
        {
            using var wrong = await VerifyAsync(new { key = key.Key }, ["wrong"]);
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }

        using var limited = await VerifyAsync(new { key = key.Key }, ["wrong"]);
        using var missing = await VerifyAsync(new { key = key.Key }, []);
        using var right = await VerifyKeyAsync(key.Key);
        using var otherCaller = await VerifyAsync(new { key = key.Key }, ["wrong"], from: "198.51.100.8");

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.Headers.RetryAfter);
        Assert.Equal("too_many_requests", (await JsonAsync(limited))["error"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.TooManyRequests, missing.StatusCode);
        Assert.True((await JsonAsync(right))["active"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.Unauthorized, otherCaller.StatusCode);

        // One row per caller partition per minute.
        var rows = await AuditAsync(AuditKinds.ApiKeyVerificationRefused);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Equal(RefusalReasons.InvalidVerifier, AuditApi.Text(row, "reason")));
        Assert.Equal([BackendAddress, "198.51.100.8"], rows.Select(r => r.ClientIp).Order(StringComparer.Ordinal));
        Assert.Empty(await AuditAsync(AuditKinds.RateLimitHit));
    }
}

/// <summary>Spec 0020 → verify step 3: the feature on without a usable secret (criterion 2).</summary>
public sealed class ApiKeyUnavailableTests(PostgresFixture postgres, KeyMaterialFixture keys)
    : ApiKeyTestBase(postgres, keys, verifierSecret: "too-short")
{
    [Fact]
    public async Task Without_a_valid_secret_verify_is_503_and_login_works()
    {
        using var response = await VerifyAsync(new { key = "x" }, ["too-short"]);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("{\"error\":\"api_keys_unavailable\"}", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.False(string.IsNullOrEmpty(await LoginApi.LoginToken(Client, Factory)));
    }
}
