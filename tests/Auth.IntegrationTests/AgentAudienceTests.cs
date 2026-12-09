using Auth.IntegrationTests.Infrastructure;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 19: two configured resources; a token for A has aud A only, and a refresh for B is invalid_grant.</summary>
public sealed class AgentAudienceTests(PostgresFixture postgres, KeyMaterialFixture keys)
    : AgentTestBase(postgres, keys, secondResource: AuthAppFactory.McpResourceB)
{
    [Fact]
    public async Task A_token_for_a_has_aud_a_and_a_refresh_for_b_is_invalid_grant()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);

        Assert.Equal([AuthAppFactory.McpResource], new JsonWebTokenHandler().ReadJsonWebToken(tokens.AccessToken).Audiences);
        using var response = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId, resource: AuthAppFactory.McpResourceB);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task A_token_for_b_has_aud_b()
    {
        var (company, _, session) = await PersonAsync();
        var client = await RegisterAsync();
        var coded = await CodeAsync(session, company, Query(client) with { Resource = AuthAppFactory.McpResourceB });

        var tokens = await TokensAsync(coded);

        Assert.Equal([AuthAppFactory.McpResourceB], new JsonWebTokenHandler().ReadJsonWebToken(tokens.AccessToken).Audiences);
    }
}
