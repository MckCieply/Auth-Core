using Microsoft.Extensions.DependencyInjection;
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

    [Fact]
    public async Task A_host_block_covers_the_subdomains_and_leaves_other_names_alone()
    {
        var (company, _, session) = await PersonAsync();
        var onSub = await RegisterAsync("https://a.example.com/callback", "web");
        var onDeep = await RegisterAsync("https://b.a.example.com/callback", "web");
        var onApex = await RegisterAsync("https://example.com/callback", "web");
        var sibling = await RegisterAsync("https://example.org/callback", "web");
        var lookalike = await RegisterAsync("https://notexample.com/callback", "web");
        var sub = await TokensAsync(await CodeAsync(session, company, Query(onSub, "https://a.example.com/callback")));
        var deep = await TokensAsync(await CodeAsync(session, company, Query(onDeep, "https://b.a.example.com/callback")));
        var apex = await TokensAsync(await CodeAsync(session, company, Query(onApex, "https://example.com/callback")));
        var org = await TokensAsync(await CodeAsync(session, company, Query(sibling, "https://example.org/callback")));
        var like = await TokensAsync(await CodeAsync(session, company, Query(lookalike, "https://notexample.com/callback")));

        var (code, output, _) = await RunCliAsync("block-client", "--host", "example.com");

        Assert.Equal(AdminCli.Done, code);
        Assert.Contains("blocked, 3 grants revoked", output, StringComparison.Ordinal);
        Assert.False(await IsLiveAsync(sub.GrantId));
        Assert.False(await IsLiveAsync(deep.GrantId));
        Assert.False(await IsLiveAsync(apex.GrantId));
        Assert.True(await IsLiveAsync(org.GrantId));
        Assert.True(await IsLiveAsync(like.GrantId));
        foreach (var redirect in new[] { "https://a.example.com/other", "https://b.a.example.com/other" })
        {
            var (response, _) = await AgentFlows.RegisterAsync(Agent, AgentFlows.RegistrationBody(redirects: [redirect], applicationType: "web"));
            Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
        }

        var (okResponse, _) = await AgentFlows.RegisterAsync(Agent, AgentFlows.RegistrationBody(redirects: ["https://notexample.com/other"], applicationType: "web"));
        Assert.Equal(System.Net.HttpStatusCode.Created, okResponse.StatusCode);
        var (_, listed, _) = await RunCliAsync("list-clients", "--blocked");
        Assert.Equal(3, listed.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Theory]
    [InlineData("com")]
    [InlineData("internal.")]
    [InlineData("COM")]
    public async Task A_host_with_one_label_cannot_be_blocked(string host)
    {
        var (code, _, error) = await RunCliAsync("block-client", "--host", host);

        Assert.Equal(AdminCli.Refused, code);
        Assert.Contains("error: single_label_host", error, StringComparison.Ordinal);
        Assert.Empty(await InDbAsync(db => db.AgentClientHostBlocks.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task An_ip_address_block_covers_nothing_else()
    {
        await RunCliAsync("block-client", "--host", "192.0.2.7");
        using var scope = Factory.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<Auth.Server.Agents.AgentClientStore>();
        var ct = TestContext.Current.CancellationToken;

        Assert.True(await store.IsHostBlockedAsync("192.0.2.7", ct));
        Assert.False(await store.IsHostBlockedAsync("10.192.0.2.7", ct));
    }

    [Fact]
    public async Task Unblocking_a_subdomain_that_a_parent_entry_covers_removes_nothing_and_names_the_entry()
    {
        await RunCliAsync("block-client", "--host", "example.com");

        var (code, output, _) = await RunCliAsync("unblock-client", "--host", "a.example.com");

        Assert.Equal(AdminCli.Done, code);
        Assert.Contains("still covered by example.com", output, StringComparison.Ordinal);
        Assert.Equal(["example.com"], await InDbAsync(db => db.AgentClientHostBlocks.AsNoTracking().Select(b => b.Host).ToListAsync(TestContext.Current.CancellationToken)));
        Assert.Empty(await AuditAsync("agent_client.unblocked"));

        var (parentCode, _, _) = await RunCliAsync("unblock-client", "--host", "example.com");

        Assert.Equal(AdminCli.Done, parentCode);
        Assert.Empty(await InDbAsync(db => db.AgentClientHostBlocks.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task Unblocking_a_subdomain_with_its_own_entry_says_when_a_parent_entry_still_covers_it()
    {
        await RunCliAsync("block-client", "--host", "example.com");
        await RunCliAsync("block-client", "--host", "a.example.com");

        var (code, output, _) = await RunCliAsync("unblock-client", "--host", "a.example.com");

        Assert.Equal(AdminCli.Done, code);
        Assert.Contains("unblocked; still covered by example.com", output, StringComparison.Ordinal);
        Assert.Equal(["example.com"], await InDbAsync(db => db.AgentClientHostBlocks.AsNoTracking().Select(b => b.Host).ToListAsync(TestContext.Current.CancellationToken)));
        Assert.Single(await AuditAsync("agent_client.unblocked"));
        using var scope = Factory.Services.CreateScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<Auth.Server.Agents.AgentClientStore>().IsHostBlockedAsync("a.example.com", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_subdomain_block_is_not_a_parent_block()
    {
        await RunCliAsync("block-client", "--host", "a.example.com");
        using var scope = Factory.Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<Auth.Server.Agents.AgentClientStore>();

        Assert.False(await store.IsHostBlockedAsync("example.com", TestContext.Current.CancellationToken));
        Assert.True(await store.IsHostBlockedAsync("B.A.example.com.", TestContext.Current.CancellationToken));
        var (code, _, error) = await RunCliAsync("unblock-client", "--host", "example.com");
        Assert.Equal(AdminCli.Refused, code);
        Assert.Contains("error: not_found", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("[::1]")]
    [InlineData("::1")]
    [InlineData("localhost.")]
    [InlineData("LOCALHOST")]
    [InlineData("127.0.0.1.")]
    [InlineData("::1.")]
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

    [Theory]
    [InlineData("agent.example:443")]
    [InlineData("https://agent.example/")]
    [InlineData("agent.example/path")]
    [InlineData("user@agent.example")]
    [InlineData("two words")]
    [InlineData("[agent.example]")]
    [InlineData("  ")]
    public async Task A_host_that_is_not_a_host_is_refused_by_block_and_unblock(string host)
    {
        var (blockCode, _, blockError) = await RunCliAsync("block-client", "--host", host);
        var (unblockCode, _, unblockError) = await RunCliAsync("unblock-client", "--host", host);

        Assert.Equal(AdminCli.Refused, blockCode);
        Assert.Contains("error: invalid_request", blockError, StringComparison.Ordinal);
        Assert.Equal(AdminCli.Refused, unblockCode);
        Assert.Contains("error: invalid_request", unblockError, StringComparison.Ordinal);
        Assert.Empty(await InDbAsync(db => db.AgentClientHostBlocks.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken)));
        Assert.Empty(await AuditAsync("agent_client.blocked"));
    }

    [Theory]
    [InlineData("Agent.Example", "agent.example")]
    [InlineData("agent.example.", "agent.example")]
    [InlineData(" AGENT.example. ", "agent.example")]
    [InlineData("[2001:DB8::1]", "2001:db8::1")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    [InlineData("192.0.2.7", "192.0.2.7")]
    [InlineData("bücher.example", "xn--bcher-kva.example")]
    public void A_host_is_normalized_to_the_form_the_endpoints_compare(string typed, string expected)
    {
        Assert.True(Auth.Server.Agents.AgentClientStore.TryNormalizeHost(typed, out var host));
        Assert.Equal(expected, host);
    }

    [Fact]
    public async Task A_host_typed_with_a_trailing_dot_revokes_the_grants_and_unblocks_in_any_spelling()
    {
        var (company, _, session) = await PersonAsync();
        var onHost = await RegisterAsync("https://agent.example/callback", "web");
        var hit = await TokensAsync(await CodeAsync(session, company, Query(onHost, "https://agent.example/callback")));

        var (code, output, _) = await RunCliAsync("block-client", "--host", "Agent.Example.");

        Assert.Equal(AdminCli.Done, code);
        Assert.Contains("blocked, 1 grants revoked", output, StringComparison.Ordinal);
        Assert.False(await IsLiveAsync(hit.GrantId));
        Assert.Equal(["agent.example"], await InDbAsync(db => db.AgentClientHostBlocks.AsNoTracking().Select(b => b.Host).ToListAsync(TestContext.Current.CancellationToken)));
        var (_, listed, _) = await RunCliAsync("list-clients", "--blocked");
        Assert.Equal("host agent.example", Assert.Single(listed.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)).Split('\t')[8]);

        var (unblockCode, _, _) = await RunCliAsync("unblock-client", "--host", "AGENT.example");

        Assert.Equal(AdminCli.Done, unblockCode);
        Assert.Empty(await InDbAsync(db => db.AgentClientHostBlocks.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_unicode_host_blocks_the_client_registered_with_its_punycode_host()
    {
        var (company, _, session) = await PersonAsync();
        var onHost = await RegisterAsync("https://xn--bcher-kva.example/callback", "web");
        var hit = await TokensAsync(await CodeAsync(session, company, Query(onHost, "https://xn--bcher-kva.example/callback")));

        var (code, output, _) = await RunCliAsync("block-client", "--host", "bücher.example");

        Assert.Equal(AdminCli.Done, code);
        Assert.Contains("blocked, 1 grants revoked", output, StringComparison.Ordinal);
        Assert.False(await IsLiveAsync(hit.GrantId));
    }

    [Fact]
    public async Task A_client_whose_client_uri_is_on_the_host_is_covered_at_every_endpoint()
    {
        var (company, _, session) = await PersonAsync();
        var (response, body) = await AgentFlows.RegisterAsync(
            Client, AgentFlows.RegistrationBody(redirects: [AgentFlows.LoopbackRedirect], clientUri: "https://agent.example/"));
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        var clientId = body.GetProperty("client_id").GetString()!;
        var tokens = await TokensAsync(await CodeAsync(session, company, Query(clientId)));

        var (code, output, _) = await RunCliAsync("block-client", "--host", "agent.example");

        Assert.Equal(AdminCli.Done, code);
        Assert.Contains("blocked, 1 grants revoked", output, StringComparison.Ordinal);
        using var authorize = await AuthorizeAsync(Query(clientId));
        Assert.Equal("invalid_client", AgentFlows.ConsentErrorOf(authorize));
        using var refresh = await RefreshAsync(tokens.RefreshToken, clientId);
        Assert.Equal("invalid_client", AgentFlows.ErrorOf(refresh));
    }

    [Theory]
    [InlineData("soft")]
    [InlineData("fullwidth")]
    [InlineData("ideographic")]
    public async Task A_client_uri_spelled_in_another_accepted_form_is_still_covered(string form)
    {
        var shy = char.ConvertFromUtf32(0xAD);
        var clientUri = form switch
        {
            "soft" => "https://exa" + shy + "mple.com/",
            "fullwidth" => "https://" + char.ConvertFromUtf32(0xFF45) + "xample.com/",
            _ => "https://example" + char.ConvertFromUtf32(0x3002) + "com/",
        };
        var (company, _, session) = await PersonAsync();
        var (response, body) = await AgentFlows.RegisterAsync(
            Client, AgentFlows.RegistrationBody(redirects: [AgentFlows.LoopbackRedirect], clientUri: clientUri));
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        var tokens = await TokensAsync(await CodeAsync(session, company, Query(body.GetProperty("client_id").GetString()!)));

        var (code, output, _) = await RunCliAsync("block-client", "--host", "example.com");

        Assert.Equal(AdminCli.Done, code);
        Assert.Contains("blocked, 1 grants revoked", output, StringComparison.Ordinal);
        Assert.False(await IsLiveAsync(tokens.GrantId));
    }

    [Fact]
    public async Task The_clients_of_a_host_come_back_in_id_order()
    {
        for (var i = 0; i < 6; i++)
        {
            await RegisterAsync("https://agent.example/callback", "web");
        }

        using var scope = Factory.Services.CreateScope();
        var ids = await scope.ServiceProvider.GetRequiredService<Auth.Server.Agents.AgentClientStore>()
            .ClientsOnHostAsync("agent.example", TestContext.Current.CancellationToken);

        Assert.Equal(6, ids.Count);
        Assert.Equal(ids.Order(StringComparer.Ordinal), ids);
    }
}
