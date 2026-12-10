using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0023, "The switch": with <c>self_registration: false</c> only the clients the operator adds exist. The manifest is read once at
/// start, so the switch takes effect at a restart: these tests start a second host on the same database with the switch off.
/// </summary>
public sealed class ClientRegistrationRestartTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    private static readonly string Doc = FakeMetadataServer.Url();

    private sealed record Seeded(string Dynamic, AgentTokens DynamicTokens, string Document, AgentTokens DocumentTokens, string Operator, AgentTokens OperatorTokens);

    private async Task<Seeded> SeedAsync()
    {
        Metadata.Serve(Doc);
        var (company, _, session) = await PersonAsync();
        var dynamic = await RegisterAsync();
        var dynamicTokens = await TokensAsync(await CodeAsync(session, company, Query(dynamic)));
        var documentTokens = await TokensAsync(await CodeAsync(session, company, Query(Doc)));
        var added = await AddOperatorClientAsync("Admitted agent");
        var addedTokens = await TokensAsync(await CodeAsync(session, company, Query(added)));
        return new Seeded(dynamic, dynamicTokens, Doc, documentTokens, added, addedTokens);
    }

    /// <summary>A restart: the same database, the switch off. The metadata handler is the fake, so a fetch would be counted.</summary>
    private AuthAppFactory Restarted() =>
        new AuthAppFactory(Postgres, Keys, Factory.DatabaseName).WithClock(Clock).WithMcp(selfRegistration: false, dynamicRegistration: false)
            .WithServices(services => services.AddHttpClient(MetadataHttpClient.Name).ConfigurePrimaryHttpMessageHandler(() => Metadata))
            .WithServices(services => services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter, RawTargetFilter>());

    private static async Task<HttpResponseMessage> AuthorizeAsync(HttpClient client, AuthorizeQuery query)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, McpPaths.Authorize + query);
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<HttpResponseMessage> RefreshAsync(HttpClient client, string refreshToken, string clientId)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["client_id"] = clientId,
        });
        return await client.PostAsync(McpPaths.Token, form, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task After_a_restart_with_the_switch_off_a_registered_client_is_invalid_client_at_authorize_and_at_refresh()
    {
        var seeded = await SeedAsync();
        var fetches = Metadata.Calls;
        await using var restarted = Restarted();
        using var agent = AgentFlows.NoRedirectClient(restarted);

        foreach (var (clientId, tokens) in new[] { (seeded.Dynamic, seeded.DynamicTokens), (seeded.Document, seeded.DocumentTokens) })
        {
            using var authorize = await AuthorizeAsync(agent, Query(clientId));
            Assert.Equal("invalid_client", AgentFlows.ConsentErrorOf(authorize));

            using var refresh = await RefreshAsync(agent, tokens.RefreshToken, clientId);
            Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
            Assert.Equal("invalid_client", AgentFlows.ErrorOf(refresh));
        }

        Assert.Equal(fetches, Metadata.Calls);
    }

    [Fact]
    public async Task The_grants_of_those_clients_stay_stored_and_an_added_client_keeps_working()
    {
        var seeded = await SeedAsync();
        await using var restarted = Restarted();
        using var agent = AgentFlows.NoRedirectClient(restarted);

        using var refresh = await RefreshAsync(agent, seeded.OperatorTokens.RefreshToken, seeded.Operator);
        using var authorize = await AuthorizeAsync(agent, Query(seeded.Operator));

        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        Assert.NotEmpty(AgentFlows.HandleOf(authorize));
        Assert.True(await IsLiveAsync(seeded.DynamicTokens.GrantId));
        Assert.True(await IsLiveAsync(seeded.DocumentTokens.GrantId));
    }
}
