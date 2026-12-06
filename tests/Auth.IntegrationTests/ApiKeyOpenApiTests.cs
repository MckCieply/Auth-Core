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

        Assert.Equal(46, operations.Count);   // 43 of 0.4.0 + verify + GET and POST /auth/org/keys (spec 0021)
        Assert.Equal(32, operations.Count(o => o.Operation["responses"]!["415"] is not null));   // 30 of 0.4.0 + verify + POST /auth/org/keys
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

    [Fact]
    public async Task The_creation_of_a_key_names_its_answers()   // spec 0021, criterion 4
    {
        var document = JsonNode.Parse(await Client.GetStringAsync("/auth/openapi/v1.json", TestContext.Current.CancellationToken))!.AsObject();
        var create = document["paths"]![OrgKeyEndpoints.KeysPath]!["post"]!.AsObject();
        string Codes(string status) => create["responses"]![status]!["description"]!.GetValue<string>();

        Assert.Equal("API keys", create["tags"]![0]!.GetValue<string>());
        Assert.NotNull(create["requestBody"]);
        Assert.NotNull(create["responses"]!["201"]);
        foreach (var code in new[] { "invalid_request", "invalid_label", "invalid_permissions", "invalid_lifetime" })
        {
            Assert.Contains(code, Codes("400"), StringComparison.Ordinal);
        }

        Assert.Contains("session_required", Codes("401"), StringComparison.Ordinal);
        foreach (var code in new[] { "confirmation_required", "permission_not_held", "permissions_changed", "forbidden" })
        {
            Assert.Contains(code, Codes("403"), StringComparison.Ordinal);
        }

        Assert.Contains("not_found", Codes("404"), StringComparison.Ordinal);
        Assert.Contains("key_limit_reached", Codes("409"), StringComparison.Ordinal);
        Assert.NotNull(create["responses"]!["415"]);
        Assert.Contains("keys:manage", document["info"]!["description"]!.GetValue<string>(), StringComparison.Ordinal);
    }
}
