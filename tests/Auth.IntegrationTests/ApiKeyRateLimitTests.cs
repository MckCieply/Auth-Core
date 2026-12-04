using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;
using Auth.Server.RateLimiting;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → Limits: while the feature is on, no per-IP policy of spec 0008 counts the verify path (criterion 14).</summary>
public sealed class ApiKeyRateLimitTests : ApiKeyTestBase
{
    private const int GeneralLimit = 20;

    public ApiKeyRateLimitTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        Factory.WithSetting(RateLimitSettings.EnabledKey, "true")
            .WithSetting(RateLimitSettings.PermitKey(RatePolicy.General), GeneralLimit.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task A_thousand_wrong_keys_from_one_end_client_leave_another_end_client_at_200()
    {
        var valid = await CreateKeyAsync(await CreateCompanyAsync());
        for (var i = 0; i < 1000; i++)
        {
            using var wrong = await VerifyKeyAsync(ApiKeyFormat.NewKey().Key);
        }

        using var other = await VerifyKeyAsync(valid.Key, "203.0.113.21");

        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        Assert.True((await JsonAsync(other))["active"]!.GetValue<bool>());
        Assert.DoesNotContain(await AuditAsync(AuditKinds.RateLimitHit), row => AuditApi.Text(row, "policy") == RatePolicies.NameOf(RatePolicy.General));
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task Other_methods_on_the_verify_path_are_not_counted_either(string method)
    {
        for (var i = 0; i < GeneralLimit + 5; i++)
        {
            using var response = await VerifyAsync(null, method: new HttpMethod(method));
            Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        }
    }

    [Fact]
    public async Task The_other_paths_keep_their_policy()
    {
        for (var i = 0; i < GeneralLimit; i++)
        {
            using var counted = await VerifyAsync(null, method: HttpMethod.Get, path: "/auth/no-such-path");
            Assert.Equal(HttpStatusCode.NotFound, counted.StatusCode);
        }

        using var limited = await VerifyAsync(null, method: HttpMethod.Get, path: "/auth/no-such-path");

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }
}
