using System.Text.Json;
using System.Text.Json.Nodes;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Auth.Server.Tenancy;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 5: one document at three addresses, every address from the issuer, exactly the pinned fields.</summary>
public sealed class McpDiscoveryTests(PostgresFixture postgres, KeyMaterialFixture keys) : SessionTestBase(postgres, keys)
{
    private const string Issuer = "http://localhost:8080/auth";

    /// <summary>The test manifest's product permissions in catalog order (= ordinal order, <c>PermissionCatalog.Permissions</c>), then offline_access.</summary>
    private static readonly string[] PinnedScopes = ["reports:approve", "reports:read", "templates:manage", "offline_access"];

    private static string Expected(bool dynamic, bool self, IEnumerable<string> scopes)
    {
        var document = new JsonObject
        {
            ["issuer"] = Issuer,
            ["authorization_endpoint"] = Issuer + "/oauth/authorize",
            ["token_endpoint"] = Issuer + "/oauth/token",
        };
        if (dynamic)
        {
            document["registration_endpoint"] = Issuer + "/oauth/register";
        }

        document["jwks_uri"] = Issuer + "/.well-known/jwks.json";
        document["response_types_supported"] = new JsonArray("code");
        document["response_modes_supported"] = new JsonArray("query");
        document["grant_types_supported"] = new JsonArray("authorization_code", "refresh_token");
        document["code_challenge_methods_supported"] = new JsonArray("S256");
        document["token_endpoint_auth_methods_supported"] = new JsonArray("none");
        document["scopes_supported"] = new JsonArray(scopes.Select(s => (JsonNode)s!).ToArray());
        document["client_id_metadata_document_supported"] = self;
        document["authorization_response_iss_parameter_supported"] = true;
        return document.ToJsonString();
    }

    private async Task<string> ReadAsync(string path, Action<HttpRequestMessage>? change = null) =>
        JsonNode.Parse(await ReadRawAsync(path, change))!.ToJsonString();

    private async Task<string> ReadRawAsync(string path, Action<HttpRequestMessage>? change = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        change?.Invoke(request);
        using var response = await Client.SendAsync(request);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task The_three_paths_answer_the_pinned_document()
    {
        Factory.WithMcp();

        foreach (var path in McpPaths.Metadata)
        {
            var raw = await ReadRawAsync(path);
            Assert.Equal(Expected(dynamic: true, self: true, PinnedScopes), JsonNode.Parse(raw)!.ToJsonString());

            // The order on the wire, read from the raw body: the member names, and the scopes without sorting.
            using var parsed = JsonDocument.Parse(raw);
            Assert.Equal(McpMetadataWriter.Fields, parsed.RootElement.EnumerateObject().Select(p => p.Name));
            Assert.Equal(PinnedScopes, parsed.RootElement.GetProperty("scopes_supported").EnumerateArray().Select(e => e.GetString()));
        }
    }

    [Fact]
    public async Task Every_address_comes_from_the_issuer()
    {
        Factory.WithMcp();

        foreach (var path in McpPaths.Metadata)
        {
            var hostile = await ReadAsync(path, request =>
            {
                request.Headers.Host = "evil.example";
                request.Headers.Add("X-Forwarded-Host", "evil.example");
                request.Headers.Add("X-Forwarded-Proto", "https");
            });

            Assert.Equal(Expected(dynamic: true, self: true, PinnedScopes), hostile);
            Assert.DoesNotContain("evil.example", hostile, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task An_issuer_with_a_trailing_slash_is_advertised_as_the_tokens_carry_it()
    {
        Factory.WithSetting("Auth:Tokens:Issuer", Issuer + "/").WithMcp();
        var session = await SessionApi.LoginAsync(Client, Factory);

        using var parsed = JsonDocument.Parse(await ReadAsync(McpPaths.OpenIdMetadata));

        // RFC 8414 section 3.3: the metadata issuer equals the iss of the tokens, character for character.
        Assert.Equal(AccessTokens.Text(session.AccessToken, "iss"), parsed.RootElement.GetProperty("issuer").GetString());
        Assert.Equal(Issuer + "/oauth/authorize", parsed.RootElement.GetProperty("authorization_endpoint").GetString());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task Registration_and_metadata_documents_follow_the_manifest(bool self, bool dynamic)
    {
        Factory.WithMcp(selfRegistration: self, dynamicRegistration: dynamic);

        var document = await ReadAsync(McpPaths.OpenIdMetadata);

        Assert.Equal(Expected(dynamic, self, PinnedScopes), document);
    }

    [Fact]
    public async Task No_built_in_is_a_scope_with_api_keys_on()
    {
        Factory.WithApiKeys().WithMcp();

        using var parsed = JsonDocument.Parse(await ReadAsync(McpPaths.AuthorizationServerMetadata));
        var scopes = parsed.RootElement.GetProperty("scopes_supported").EnumerateArray().Select(e => e.GetString()!).ToList();

        Assert.DoesNotContain("*", scopes);
        Assert.DoesNotContain(PermissionCatalog.KeysManage, scopes);
        Assert.DoesNotContain(scopes, PermissionCatalog.IsBuiltIn);
        Assert.Equal(AgentScopes.OfflineAccess, scopes[^1]);
    }

    [Theory]
    [InlineData("id_token_signing_alg_values_supported")]
    [InlineData("subject_types_supported")]
    [InlineData("claims_supported")]
    [InlineData("claims_parameter_supported")]
    [InlineData("request_uri_parameter_supported")]
    [InlineData("prompt_values_supported")]
    [InlineData("request_parameter_supported")]
    [InlineData("userinfo_endpoint")]
    [InlineData("end_session_endpoint")]
    [InlineData("introspection_endpoint")]
    [InlineData("revocation_endpoint")]
    [InlineData("require_pushed_authorization_requests")]
    [InlineData("tls_client_certificate_bound_access_tokens")]
    public async Task An_openid_or_unused_field_is_never_listed(string field)
    {
        Factory.WithMcp();

        Assert.DoesNotContain($"\"{field}\"", await ReadAsync(McpPaths.OpenIdMetadata), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_slash_form_of_a_metadata_path_answers_the_same_document()
    {
        Factory.WithMcp();

        foreach (var path in McpPaths.Metadata)
        {
            Assert.Equal(Expected(dynamic: true, self: true, PinnedScopes), await ReadAsync(path + "/"));
        }
    }
}
