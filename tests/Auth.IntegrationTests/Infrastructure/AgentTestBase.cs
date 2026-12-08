using System.Net;
using Auth.Infrastructure.Persistence;
using Auth.Server.Agents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>
/// The base of spec 0023's flow tests (plan 0023): the feature on, one resource, the consent URL, and the metadata client answered by
/// <see cref="Metadata"/>. A test may still configure the host (WithRemoteAddressHeader, WithSetting) before its first request.
/// </summary>
public abstract class AgentTestBase : AuditTestBase
{
    protected AgentTestBase(PostgresFixture postgres, KeyMaterialFixture keys, bool selfRegistration = true, bool dynamicRegistration = true)
        : base(postgres, keys)
    {
        Factory.WithMcp(selfRegistration, dynamicRegistration)
            .WithServices(services => services.AddHttpClient(MetadataHttpClient.Name).ConfigurePrimaryHttpMessageHandler(() => Metadata));
    }

    protected FakeMetadataServer Metadata { get; } = new();

    /// <summary>Resolves a metadata-document client as the authorization endpoint would, from the address prefix given.</summary>
    protected async Task<string?> ResolveAsync(string url, string? prefix = "203.0.113.7")
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ClientMetadataResolver>()
            .ResolveAsync(url, prefix, TestContext.Current.CancellationToken);
    }

    /// <summary>Creates <paramref name="count"/> dynamic clients registered from <paramref name="prefix"/>, as the register endpoint would.</summary>
    protected async Task SeedClientsAsync(string? prefix, int count)
    {
        for (var i = 0; i < count; i++)
        {
            await using var scope = Factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AgentClientStore>().CreateAsync(
                new NewAgentClient(RegistrationEndpoint.NewClientId(), AgentClient.Dynamic, "Seeded " + i, null, [AgentFlows.LoopbackRedirect],
                    prefix, null),
                TestContext.Current.CancellationToken);
        }
    }

    protected Task<AgentClient?> ClientRowAsync(string clientId) =>
        InDbAsync(db => db.AgentClients.AsNoTracking().SingleOrDefaultAsync(c => c.ClientId == clientId, TestContext.Current.CancellationToken));

    private HttpClient? _agent;

    /// <summary>The browser's and the agent's client: never follows a redirect.</summary>
    protected HttpClient Agent => _agent ??= AgentFlows.NoRedirectClient(Factory);

    protected AgentBrowser Browser { get; } = new();

    protected async Task<string> RegisterAsync(string redirect = AgentFlows.LoopbackRedirect, string applicationType = "native")
    {
        var (response, body) = await AgentFlows.RegisterAsync(Client, AgentFlows.RegistrationBody(redirects: [redirect], applicationType: applicationType));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return body.GetProperty("client_id").GetString()!;
    }

    /// <summary>A valid request for <paramref name="clientId"/> from port 33418 of the loopback redirect, with a fresh verifier.</summary>
    protected static AuthorizeQuery Query(string clientId, string redirect = "http://127.0.0.1:33418/callback")
    {
        var verifier = AgentFlows.NewVerifier();
        return new AuthorizeQuery(clientId, redirect, AgentFlows.ChallengeOf(verifier), Verifier: verifier);
    }

    protected async Task<HttpResponseMessage> AuthorizeAsync(AuthorizeQuery query, AgentBrowser? browser = null) =>
        await AuthorizeRawAsync(McpPaths.Authorize + query, browser);

    protected async Task<HttpResponseMessage> AuthorizeRawAsync(string pathAndQuery, AgentBrowser? browser = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, pathAndQuery);
        (browser ?? Browser).AddTo(request);
        var response = await Agent.SendAsync(request, TestContext.Current.CancellationToken);
        (browser ?? Browser).Apply(response);
        return response;
    }

    public sealed record Started(string ClientId, AuthorizeQuery Query, string Handle, string Label);

    /// <summary>A first arrival in <paramref name="browser"/> (the test's own by default); registers a client when no query is given.</summary>
    protected async Task<Started> StartAsync(AuthorizeQuery? query = null, AgentBrowser? browser = null)
    {
        query ??= Query(await RegisterAsync());
        var before = (browser ?? Browser).BindingCookies.ToHashSet(StringComparer.Ordinal);
        using var response = await AuthorizeAsync(query, browser);
        var handle = AgentFlows.HandleOf(response);
        var cookie = Assert.Single((browser ?? Browser).BindingCookies, c => !before.Contains(c));
        return new Started(query.ClientId, query, handle, cookie[BindingCookies.Prefix.Length..]);
    }

    protected Task<PendingAgentRequest> PendingRowAsync(string handle)
    {
        var hash = AgentSecrets.Hash(handle);
        return InDbAsync(db => db.PendingAgentRequests.AsNoTracking().SingleAsync(r => r.HandleHash == hash, TestContext.Current.CancellationToken));
    }

    public override async ValueTask DisposeAsync()
    {
        _agent?.Dispose();
        await base.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
