using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Admin;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 24.</summary>
public sealed class AgentClientCliTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task Add_client_prints_the_id_writes_the_audit_and_the_client_works()
    {
        var (code, output, _) = await RunCliAsync("add-client", "--name", "Admitted agent", "--redirect-uri", "http://127.0.0.1/callback");

        Assert.Equal(AdminCli.Done, code);
        var clientId = output.Trim();
        Assert.Equal("operator", (await ClientRowAsync(clientId))!.Method);
        Assert.Null((await ClientRowAsync(clientId))!.RegisteredFrom);
        Assert.Contains(clientId, (await SingleAsync("agent_client.added")).Details, StringComparison.Ordinal);
        var (company, _, session) = await PersonAsync();
        await TokensAsync(await CodeAsync(session, company, Query(clientId)));
    }

    [Fact]
    public async Task Add_client_refuses_a_broken_redirect_uri()
    {
        var (code, _, error) = await RunCliAsync("add-client", "--name", "Agent", "--redirect-uri", "myapp:/callback");

        Assert.Equal(AdminCli.Refused, code);
        Assert.Contains("invalid_redirect_uri", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_clients_prints_newest_first_and_filters_blocked()
    {
        var first = await RegisterAsync();
        Clock.Advance(TimeSpan.FromSeconds(1));
        var second = await RegisterAsync();
        await RunCliAsync("block-client", "--client", first);

        var (listCode, all, listError) = await RunCliAsync("list-clients");
        Assert.True(listCode == 0, listError);
        var (_, blocked, _) = await RunCliAsync("list-clients", "--blocked");

        Assert.Equal([second, first], all.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t')[0]));
        Assert.Equal([first], blocked.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t')[0]));
        Assert.Equal(9, all.ReplaceLineEndings("\n").Split('\n')[0].Split('\t').Length);
    }

    [Fact]
    public async Task Blocking_a_client_revokes_every_grant_and_writes_the_audit()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);

        var (code, _, _) = await RunCliAsync("block-client", "--client", coded.Started.ClientId);

        Assert.Equal(AdminCli.Done, code);
        using var refresh = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);
        Assert.Equal("invalid_client", AgentFlows.ErrorOf(refresh));
        Assert.Equal(AgentGrant.ReasonClientBlocked, (await InDbAsync(db => db.AgentGrants.AsNoTracking()
            .SingleAsync(TestContext.Current.CancellationToken))).RevokedReason);
        Assert.Contains("\"grants_revoked\":1", (await SingleAsync("agent_client.blocked")).Details!.Replace(" ", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Single(await AuditAsync("agent.grant_revoked"));
    }

    [Fact]
    public async Task A_host_block_covers_existing_and_future_clients_on_the_host()
    {
        var existing = await RegisterAsync("https://agent.example/callback", "web");

        await RunCliAsync("block-client", "--host", "agent.example");

        using var authorize = await AuthorizeAsync(Query(existing, "https://agent.example/callback"));
        Assert.Equal("invalid_client", AgentFlows.ConsentErrorOf(authorize));
        var (response, _) = await AgentFlows.RegisterAsync(Agent, AgentFlows.RegistrationBody(redirects: ["https://agent.example/other"], applicationType: "web"));
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_host_block_revokes_the_grants_on_the_host_and_list_clients_shows_it()
    {
        var (company, _, session) = await PersonAsync();
        var onHost = await RegisterAsync("https://agent.example/callback", "web");
        var elsewhere = await RegisterAsync("https://other.example/callback", "web");
        var hit = await TokensAsync(await CodeAsync(session, company, Query(onHost, "https://agent.example/callback")));
        var kept = await TokensAsync(await CodeAsync(session, company, Query(elsewhere, "https://other.example/callback")));

        var (code, output, _) = await RunCliAsync("block-client", "--host", "agent.example");

        Assert.Equal(AdminCli.Done, code);
        Assert.Contains("blocked, 1 grants revoked", output, StringComparison.Ordinal);
        Assert.False(await IsLiveAsync(hit.GrantId));
        Assert.True(await IsLiveAsync(kept.GrantId));
        Assert.Contains("\"grants_revoked\":1", (await SingleAsync("agent_client.blocked")).Details!.Replace(" ", "", StringComparison.Ordinal), StringComparison.Ordinal);
        var (_, blocked, _) = await RunCliAsync("list-clients", "--blocked");
        var fields = Assert.Single(blocked.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)).Split('\t');
        Assert.Equal(onHost, fields[0]);
        Assert.Equal("host agent.example", fields[8]);   // not blocked by id: the host row refuses it
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("[::1]")]
    public async Task A_loopback_host_cannot_be_blocked(string host)
    {
        var (code, _, error) = await RunCliAsync("block-client", "--host", host);

        Assert.Equal(AdminCli.Refused, code);
        Assert.Contains("error: loopback_host", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unblocking_restores_no_grant()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        await RunCliAsync("block-client", "--client", coded.Started.ClientId);

        var (code, _, _) = await RunCliAsync("unblock-client", "--client", coded.Started.ClientId);

        Assert.Equal(AdminCli.Done, code);
        using var refresh = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(refresh));
        Assert.Single(await AuditAsync("agent_client.unblocked"));
    }
}
