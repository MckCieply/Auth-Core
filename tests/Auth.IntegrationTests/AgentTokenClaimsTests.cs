using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 18: the agent access token.</summary>
public sealed class AgentTokenClaimsTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task The_token_holds_exactly_the_claims_of_the_table()
    {
        var (company, userId, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);

        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(tokens.AccessToken);

        Assert.Equal("at+jwt", jwt.Typ);
        var payload = JsonDocument.Parse(Base64UrlDecode(tokens.AccessToken.Split('.')[1])).RootElement;
        Assert.Equal(
            ["aud", "client_id", "exp", "grant_id", "iat", "iss", "jti", "oi_tkn_id", "org_id", "org_kind", "permissions", "roles", "scope", "sub"],
            payload.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(JsonValueKind.String, payload.GetProperty("aud").ValueKind);
        Assert.Equal(AuthAppFactory.McpResource, payload.GetProperty("aud").GetString());
        Assert.Equal(JsonValueKind.Array, payload.GetProperty("roles").ValueKind);
        Assert.Equal(0, payload.GetProperty("roles").GetArrayLength());
        Assert.Equal(["reports:read"], payload.GetProperty("permissions").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(JsonValueKind.String, payload.GetProperty("scope").ValueKind);
        Assert.Equal("reports:read", payload.GetProperty("scope").GetString());
        Assert.Equal(coded.Started.ClientId, payload.GetProperty("client_id").GetString());
        Assert.Equal(tokens.GrantId.ToString(), payload.GetProperty("grant_id").GetString());
        Assert.Equal(userId.ToString(), payload.GetProperty("sub").GetString());
        Assert.Equal("http://localhost:8080/auth", payload.GetProperty("iss").GetString()!.TrimEnd('/'));
    }

    [Theory]
    [InlineData("/auth/me")]
    [InlineData("/auth/org/members")]
    [InlineData("/auth/account/agents")]
    public async Task Auth_cores_own_api_answers_an_agent_token_401(string path)
    {
        var (company, _, session) = await PersonAsync();
        var tokens = await TokensAsync(await CodeAsync(session, company));
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static byte[] Base64UrlDecode(string value) => System.Buffers.Text.Base64Url.DecodeFromChars(value);
}
