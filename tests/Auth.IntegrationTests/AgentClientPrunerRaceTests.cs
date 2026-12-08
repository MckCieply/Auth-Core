using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023 → Storage and Lock order: the pruner decides again under the client's row lock.</summary>
public sealed class AgentClientPrunerRaceTests : AgentTestBase
{
    private readonly StatementPause _pause = new("SELECT \"ApplicationId\" AS \"Value\" FROM \"AgentClients\"");

    public AgentClientPrunerRaceTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        Factory.WithServices(services => services.ConfigureDbContext<AuthDbContext>(options => options.AddInterceptors(_pause)));
    }

    [Fact]
    public async Task A_grant_made_while_the_pruner_waits_keeps_its_client()
    {
        var client = await RegisterAsync();
        Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(1));   // unused for an hour: on the pruner's list
        var (company, _, session) = await PersonAsync();   // signed in after the jump: an access token lives minutes

        _pause.Arm();
        var pruning = RunAgentPrunerAsync();
        await _pause.Reached;   // the list is made; the client's row is not locked yet
        var coded = await CodeAsync(session, company, Query(client));
        var tokens = await TokensAsync(coded);
        _pause.Release();
        var counts = await pruning;

        Assert.Equal(0, counts.Clients);
        Assert.NotNull(await ClientRowAsync(client));
        Assert.True(await IsLiveAsync(tokens.GrantId));
    }
}
