using System.Text.Json.Nodes;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → OpenAPI, the on case. The off case is <see cref="OpenApiHardeningTests"/>, unchanged.</summary>
public sealed class ApiKeyOpenApiTests(PostgresFixture postgres, KeyMaterialFixture keys) : ApiKeyTestBase(postgres, keys)
{
    [Fact]
    public async Task With_the_feature_on_the_document_describes_verify_and_its_scheme()
    {
        var document = JsonNode.Parse(await Client.GetStringAsync("/auth/openapi/v1.json", TestContext.Current.CancellationToken))!.AsObject();
        var operations = document["paths"]!.AsObject().SelectMany(p => p.Value!.AsObject().Select(o => (Key: o.Key.ToUpperInvariant() + " " + p.Key, Operation: o.Value!.AsObject()))).ToList();
        var verify = Assert.Single(operations, o => o.Key == "POST " + ApiKeyPaths.Verify).Operation;

        Assert.Equal(45, operations.Count);   // 43 of 0.4.0 + verify + GET /auth/org/keys (spec 0021)
        Assert.Equal(31, operations.Count(o => o.Operation["responses"]!["415"] is not null));   // 30 of 0.4.0 + verify
        Assert.NotNull(verify["requestBody"]);
        foreach (var status in new[] { "200", "400", "401", "415", "429", "503" })
        {
            Assert.NotNull(verify["responses"]![status]);
        }

        Assert.Contains("invalid_verifier", verify["responses"]!["401"]!["description"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains("api_keys_unavailable", verify["responses"]!["503"]!["description"]!.GetValue<string>(), StringComparison.Ordinal);
        var scheme = document["components"]!["securitySchemes"]!["AuthCoreVerifier"]!;
        Assert.Equal("apiKey", scheme["type"]!.GetValue<string>());
        Assert.Equal("header", scheme["in"]!.GetValue<string>());
        Assert.Equal(ApiKeyPaths.VerifierHeader, scheme["name"]!.GetValue<string>());
        Assert.Equal("AuthCoreVerifier", verify["security"]![0]!.AsObject().Single().Key);
    }
}
