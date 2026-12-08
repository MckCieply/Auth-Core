using System.Net;
using System.Net.Http.Json;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 23: one live grant per person, company, client and resource (Decision 22).</summary>
public sealed class AgentGrantReplacementTests : AgentTestBase
{
    // The first write of the redemption: the grant check holds its locks, nothing of the redemption is written yet. A second redemption must queue at the client row.
    private readonly StatementPause _pause = new("UPDATE \"Agent");

    public AgentGrantReplacementTests(PostgresFixture postgres, KeyMaterialFixture keys) : base(postgres, keys) =>
        Factory.WithServices(services => services.ConfigureDbContext<AuthDbContext>(options => options.AddInterceptors(_pause)));

    [Fact]
    public async Task The_older_grant_works_until_the_new_code_is_redeemed_and_is_then_replaced()
    {
        var (company, _, session) = await PersonAsync();
        var first = await CodeAsync(session, company);
        var older = await TokensAsync(first);
        var second = await CodeAsync(session, company, Query(first.Started.ClientId));

        using (var refresh = await RefreshAsync(older.RefreshToken, first.Started.ClientId))
        {
            Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
            older = older with { RefreshToken = (await refresh.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(
                TestContext.Current.CancellationToken)).GetProperty("refresh_token").GetString()! };
        }

        await TokensAsync(second);

        using var after = await RefreshAsync(older.RefreshToken, first.Started.ClientId);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(after));
        var row = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(g => g.Id == older.GrantId, TestContext.Current.CancellationToken));
        Assert.Equal(AgentGrant.ReasonReplaced, row.RevokedReason);
    }

    [Fact]
    public async Task An_old_grant_ended_by_a_password_change_is_replaced_without_an_index_violation()
    {
        var (company, _, session) = await PersonAsync();
        var first = await CodeAsync(session, company);
        var older = await TokensAsync(first);
        await RevokeAuthorizationsOfAsync(older.GrantId);   // as RevokeBySubjectAsync leaves it: authorization revoked, RevokedAt null

        var second = await CodeAsync(session, company, Query(first.Started.ClientId));
        using var response = await TokenAsync(CodeForm(second));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(AgentGrant.ReasonReplaced, (await InDbAsync(db => db.AgentGrants.AsNoTracking()
            .SingleAsync(g => g.Id == older.GrantId, TestContext.Current.CancellationToken))).RevokedReason);
    }

    [Fact]
    public async Task Revoking_a_grant_that_is_already_revoked_changes_nothing()
    {
        var (company, _, session) = await PersonAsync();
        var grantId = (await TokensAsync(await CodeAsync(session, company))).GrantId;
        await using var scope = Factory.Services.CreateAsyncScope();
        var revoker = scope.ServiceProvider.GetRequiredService<AgentGrantRevoker>();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        Assert.True(await revoker.RevokeAsync(grantId, AgentGrant.ReasonEnded, null, audited: true, TestContext.Current.CancellationToken));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.False(await revoker.RevokeAsync(grantId, AgentGrant.ReasonReplaced, null, audited: true, TestContext.Current.CancellationToken));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var grant = await InDbAsync(d => d.AgentGrants.AsNoTracking().SingleAsync(g => g.Id == grantId, TestContext.Current.CancellationToken));
        Assert.Equal(AgentGrant.ReasonEnded, grant.RevokedReason);
        Assert.Equal(1, await InDbAsync(d => d.AuditEvents.CountAsync(a => a.Kind == Auth.Server.Audit.AuditKinds.AgentGrantRevoked, TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task An_old_grant_past_its_refresh_slide_is_replaced_too()
    {
        var (company, _, session) = await PersonAsync();
        var first = await CodeAsync(session, company);
        var older = await TokensAsync(first);
        Clock.Advance(TimeSpan.FromDays(15));
        session = await SessionApi.LoginAsync(Client, "person@acme.test", UserPassword);

        var second = await CodeAsync(session, company, Query(first.Started.ClientId));
        using var response = await TokenAsync(CodeForm(second));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(AgentGrant.ReasonReplaced, (await InDbAsync(db => db.AgentGrants.AsNoTracking()
            .SingleAsync(g => g.Id == older.GrantId, TestContext.Current.CancellationToken))).RevokedReason);
    }

    [Fact]
    public async Task Two_first_redemptions_for_one_client_at_once_both_succeed_and_the_second_replaces_the_first()
    {
        var (company, _, session) = await PersonAsync();
        var a = await CodeAsync(session, company);
        Clock.Advance(TimeSpan.FromSeconds(1));
        var b = await CodeAsync(session, company, Query(a.Started.ClientId));

        _pause.Arm();   // after both codes: issuing a code writes the AgentGrants and AgentClients rows too
        var first = TokenAsync(CodeForm(a));
        await _pause.Reached;   // a holds the client row and the grant row; it has written nothing yet
        var second = TokenAsync(CodeForm(b));
        await HeldLock.WaitForWaitersAsync(Factory, 1, second);   // b queues behind a; it never runs beside it
        _pause.Release();
        using var answerA = await first;
        using var answerB = await second;

        Assert.Equal(HttpStatusCode.OK, answerA.StatusCode);
        Assert.Equal(HttpStatusCode.OK, answerB.StatusCode);
        var grants = await InDbAsync(db => db.AgentGrants.AsNoTracking().OrderBy(g => g.CreatedAt).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(AgentGrant.ReasonReplaced, grants[0].RevokedReason);
        Assert.Null(grants[1].RevokedAt);
    }

    [Fact]
    public async Task A_concurrent_second_redemption_ends_the_grant()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);

        _pause.Arm();
        var first = TokenAsync(CodeForm(coded));
        await _pause.Reached;   // the first redemption holds the locks; the code's redemption is not committed
        var replay = TokenAsync(CodeForm(coded));
        await HeldLock.WaitForWaitersAsync(Factory, 1, replay);
        _pause.Release();
        using var answer = await first;
        using var replayed = await replay;

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(replayed));
        var grant = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken));
        Assert.Equal(AgentGrant.ReasonEnded, grant.RevokedReason);
        var tokens = await answer.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(TestContext.Current.CancellationToken);
        using var refresh = await RefreshAsync(tokens.GetProperty("refresh_token").GetString()!, coded.Started.ClientId);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(refresh));   // the first redemption's tokens end with the grant
    }

    private Task<int> RevokeAuthorizationsOfAsync(Guid grantId) => InDbAsync(db => db.Database.ExecuteSqlAsync(
        $"""UPDATE "OpenIddictAuthorizations" SET "Status" = 'revoked' WHERE "Id" = (SELECT "AuthorizationId" FROM "AgentGrants" WHERE "Id" = {grantId})""",
        TestContext.Current.CancellationToken));
}
