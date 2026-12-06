using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Api;
using Auth.Server.ApiKeys;
using Auth.Server.RateLimiting;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0020 → feature off (criterion 19): the verify path is an unmapped <c>/auth</c> path in every respect (status, headers, body,
/// per-IP policy), and the description and the options are those of 0.4.0. The host has the default manifest (keys off), the per-IP
/// limiter on with a small General permit, and a verifier secret that nothing may read.
/// </summary>
public sealed class ApiKeyFeatureOffTests : AuditTestBase
{
    private const string Unmapped = "/auth/no-such-path";
    private const string DocumentUrl = "/auth/openapi/v1.json";

    private static readonly string[] Methods = ["GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS"];

    private readonly string _verifierSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    public ApiKeyFeatureOffTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        Factory.WithSetting(RateLimitSettings.EnabledKey, "true")
            .WithSetting(RateLimitSettings.PermitKey(RatePolicy.General), "3")
            .WithSetting(ApiKeySettings.VerifierSecretKey, _verifierSecret);
    }

    [Fact]
    public async Task Every_method_on_verify_answers_as_an_unmapped_path()
    {
        for (var i = 0; i < Methods.Length; i++)
        {
            var remote = "198.51.100." + (20 + i);   // two requests per address, under the General permit of 3
            using var verify = await SendAsync(Methods[i], ApiKeyPaths.Verify, remote);
            using var unmapped = await SendAsync(Methods[i], Unmapped, remote);

            Assert.Equal(await Fingerprint(unmapped), await Fingerprint(verify));
        }
    }

    [Fact]
    public async Task Verify_shares_the_per_ip_policy_of_an_unmapped_path()
    {
        // Three requests of one address to verify use up its General permit, so the unmapped path is refused next; and the other way round.
        for (var i = 0; i < 3; i++)
        {
            using var answered = await SendAsync("POST", ApiKeyPaths.Verify, "198.51.100.40");
            Assert.NotEqual(HttpStatusCode.TooManyRequests, answered.StatusCode);
        }

        using var unmappedRefused = await SendAsync("POST", Unmapped, "198.51.100.40");

        for (var i = 0; i < 3; i++)
        {
            using var answered = await SendAsync("GET", Unmapped, "198.51.100.41");
            Assert.NotEqual(HttpStatusCode.TooManyRequests, answered.StatusCode);
        }

        using var verifyRefused = await SendAsync("GET", ApiKeyPaths.Verify, "198.51.100.41");

        Assert.Equal(HttpStatusCode.TooManyRequests, unmappedRefused.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, verifyRefused.StatusCode);
        Assert.Equal(await Fingerprint(unmappedRefused), await Fingerprint(verifyRefused));   // the clock stands still: the same Retry-After
    }

    [Fact]
    public async Task The_description_is_the_on_description_without_verify()
    {
        await using var on = new AuthAppFactory(Postgres, Keys).WithApiKeys();
        using var onClient = on.CreateClient();
        var offText = await Client.GetStringAsync(DocumentUrl, TestContext.Current.CancellationToken);
        var off = JsonNode.Parse(offText)!;
        var reduced = JsonNode.Parse(await onClient.GetStringAsync(DocumentUrl, TestContext.Current.CancellationToken))!;

        Assert.True(reduced["paths"]!.AsObject().Remove(ApiKeyPaths.Verify));
        Assert.True(reduced["components"]!["securitySchemes"]!.AsObject().Remove(OpenApiSetup.VerifierScheme));
        var schemas = reduced["components"]!["schemas"]!.AsObject();
        schemas.Remove("KeyVerificationRequest");
        schemas.Remove("KeyVerificationResponse");

        // Spec 0021: the key manager's three operations, their shapes and the sentence that names keys:manage exist only while keys are on.
        reduced["paths"]!.AsObject().Remove(OrgKeyEndpoints.KeysPath);
        reduced["paths"]!.AsObject().Remove(OrgKeyEndpoints.KeysPath + "/{id}");
        foreach (var name in schemas.Select(s => s.Key).Where(k => k.StartsWith("OrgKey", StringComparison.Ordinal)).ToList())
        {
            schemas.Remove(name);
        }

        var info = reduced["info"]!.AsObject();
        info["description"] = info["description"]!.GetValue<string>()
            .Replace(OpenApiSetup.GuardSentenceWithKeys, OpenApiSetup.GuardSentence, StringComparison.Ordinal);
        if (reduced["tags"] is JsonArray tags)
        {
            foreach (var tag in tags.Where(t => t!["name"]!.GetValue<string>() == "API keys").ToList())
            {
                tags.Remove(tag);
            }
        }

        Assert.True(JsonNode.DeepEquals(off, reduced), "off:\n" + offText + "\n\non, without verify:\n" + reduced.ToJsonString());
        foreach (var part in new[] { "keys/verify", OpenApiSetup.VerifierScheme, ApiKeyPaths.VerifierHeader, "KeyVerification", "api_keys", "keys:manage", "OrgKey", "org/keys" })
        {
            Assert.DoesNotContain(part, offText, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_options_are_the_same_with_the_feature_on()
    {
        await using var on = new AuthAppFactory(Postgres, Keys).WithApiKeys();
        using var onClient = on.CreateClient();
        using var offAnswer = await Client.GetAsync("/auth/options", TestContext.Current.CancellationToken);
        using var onAnswer = await onClient.GetAsync("/auth/options", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, offAnswer.StatusCode);
        Assert.Equal(HttpStatusCode.OK, onAnswer.StatusCode);
        Assert.Equal(offAnswer.Content.Headers.ContentType?.ToString(), onAnswer.Content.Headers.ContentType?.ToString());
        Assert.Equal(
            await offAnswer.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            await onAnswer.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>A request as a backend would send it: the verifier header, and for a method with a body, a well-formed key.</summary>
    private async Task<HttpResponseMessage> SendAsync(string method, string path, string remote)
    {
        var body = method is "GET" or "HEAD"
            ? null
            : JsonSerializer.Serialize(new { key = ApiKeyFormat.NewKey().Key, client_ip = "203.0.113.20" });
        using var request = RateLimitApi.Request(new HttpMethod(method), path, remote, null, body);
        request.Headers.TryAddWithoutValidation(ApiKeyPaths.VerifierHeader, _verifierSecret);
        return await Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static Task<string> Fingerprint(HttpResponseMessage response) => ResponseFingerprint.OfAsync(response);
}
