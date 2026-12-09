using System.Net;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 17: a failure after the grant's writes and before the commit leaves nothing changed.</summary>
public sealed class AgentTokenAtomicityTests : AgentTestBase
{
    private readonly StatementFault _fault = new("INSERT INTO \"OpenIddictTokens\"");

    public AgentTokenAtomicityTests(PostgresFixture postgres, KeyMaterialFixture keys) : base(postgres, keys) =>
        Factory.WithServices(services => services.ConfigureDbContext<AuthDbContext>(options => options.AddInterceptors(_fault)));

    [Fact]
    public async Task A_failed_redemption_changes_nothing_and_a_retry_succeeds()
    {
        var (company, _, session) = await PersonAsync();
        var first = await CodeAsync(session, company);
        var older = await TokensAsync(first);
        Clock.Advance(TimeSpan.FromSeconds(1));
        var coded = await CodeAsync(session, company, Query(first.Started.ClientId));

        _fault.Armed = true;
        using var failed = await TokenAsync(CodeForm(coded));
        Assert.True(_fault.Fired);
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);

        var grants = await InDbAsync(db => db.AgentGrants.AsNoTracking().OrderBy(g => g.CreatedAt).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Null(grants[0].RevokedAt);
        Assert.Null(grants[1].FirstUsedAt);
        using (var refresh = await RefreshAsync(older.RefreshToken, coded.Started.ClientId))
        {
            Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        }

        using var retry = await TokenAsync(CodeForm(coded));
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(AgentGrant.ReasonReplaced,
            (await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(g => g.Id == grants[0].Id, TestContext.Current.CancellationToken))).RevokedReason);
    }
}
