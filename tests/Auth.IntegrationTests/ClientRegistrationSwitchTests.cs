using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 10: with self_registration false nobody registers and no metadata document is fetched.</summary>
public sealed class ClientRegistrationSwitchTests(PostgresFixture postgres, KeyMaterialFixture keys)
    : AgentTestBase(postgres, keys, selfRegistration: false, dynamicRegistration: false)
{
    [Fact]
    public async Task Registration_answers_as_an_unmapped_path()
    {
        using var unmapped = await Client.PostAsync("/auth/no-such-path", new StringContent("{}"), TestContext.Current.CancellationToken);
        var (response, _) = await AgentFlows.RegisterAsync(Client);

        Assert.Equal(await McpHost.FingerprintAsync(unmapped), await McpHost.FingerprintAsync(response));
    }

    [Fact]
    public async Task An_unknown_https_client_id_is_invalid_client_without_a_fetch()
    {
        Metadata.Serve(FakeMetadataServer.Url());

        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(FakeMetadataServer.Url()));
        Assert.Equal(0, Metadata.Calls);
    }

    [Fact]
    public async Task An_unknown_https_client_id_at_authorize_is_invalid_client_without_a_fetch()
    {
        var url = FakeMetadataServer.Url();
        Metadata.Serve(url);

        using var response = await AuthorizeAsync(Query(url));

        Assert.Equal("invalid_client", AgentFlows.ConsentErrorOf(response));
        Assert.Equal(0, Metadata.Calls);
    }

    [Fact]
    public async Task An_added_client_works_with_self_registration_off()
    {
        var (code, output, _) = await RunCliAsync("add-client", "--name", "Admitted agent", "--redirect-uri", "http://127.0.0.1/callback");
        Assert.Equal(0, code);
        var (company, _, session) = await PersonAsync();

        var tokens = await TokensAsync(await CodeAsync(session, company, Query(output.Trim())));

        Assert.True(await IsLiveAsync(tokens.GrantId));
    }
}
