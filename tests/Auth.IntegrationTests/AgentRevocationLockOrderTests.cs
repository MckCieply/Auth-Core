using System.Net;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0023 → Lock order: a password reset takes the account row, then the person's tokens, then the authorizations. A revocation of an
/// agent grant (removal, company deletion, DELETE, the pruner) must never hold a token or an authorization while it waits for the account,
/// and must take the tokens before the authorization. The pauses hold the reset between two of its steps.
/// </summary>
public sealed class AgentRevocationLockOrderTests : AgentTestBase
{
    private readonly StatementPause _tokenRevoke = new("UPDATE \"OpenIddictTokens\"");
    private readonly StatementPause _authorizationRevoke = new("UPDATE \"OpenIddictAuthorizations\"");
    private readonly StatementPause _accountTokenDelete = new("DELETE FROM \"OpenIddictTokens\" AS o");   // the account deletion's, by subject
    private readonly StatementPause _authorizationPrune = new("DELETE FROM \"OpenIddictAuthorizations\"");   // the library's authorization prune, inside the pruner's transaction
    private readonly StatementPause _tokenDelete = new(
        "DELETE FROM \"OpenIddictTokens\" WHERE \"AuthorizationId\" IN (SELECT \"AuthorizationId\" FROM \"AgentGrants\"");   // the agent pruner's own statement, never the token pruner's

    public AgentRevocationLockOrderTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        Factory.WithoutHostedService<Auth.Server.Sessions.TokenPruningService>();   // the test runs the pass itself, on the advanced clock
        Factory.WithServices(services => services.ConfigureDbContext<AuthDbContext>(options => options.AddInterceptors(_tokenRevoke, _authorizationRevoke, _tokenDelete, _accountTokenDelete, _authorizationPrune)));
    }

    private async Task<Task<HttpResponseMessage>> StartResetAsync(string email)
    {
        using (var forgot = await AccountApi.Forgot(Client, email))
        {
            await AccountApi.AssertEmptyAsync(forgot, HttpStatusCode.Accepted);
        }

        await DispatchAsync();
        return AccountApi.Reset(Client, TokenIn(Mail.Sent[^1]), UserPassword + "-reset");
    }

    [Fact]
    public async Task A_removal_of_a_member_with_no_other_space_and_a_password_reset_at_once_both_finish()
    {
        var (company, _, admin) = await PersonAsync("boss@acme.test");
        var member = await AddMemberAsync(company, "member@acme.test", "user");
        await SetMemberRoleAsync(member, await AddRoleAsync(company, "Readers", "reports:read"));
        var grantId = (await TokensAsync(await CodeAsync(await SessionApi.LoginAsync(Client, "member@acme.test", UserPassword), company))).GrantId;

        // The reset holds the account row and waits before it revokes the person's tokens.
        _tokenRevoke.Arm();
        var reset = await StartResetAsync("member@acme.test");
        await _tokenRevoke.Reached;
        // The removal deletes the membership, then waits for the account row; it holds no token or authorization yet.
        var removal = SendAsync(HttpMethod.Delete, $"/auth/org/members/{member}", admin.AccessToken, admin.RefreshToken);
        await HeldLock.WaitForWaitersAsync(Factory, 1, removal);
        _tokenRevoke.Release();

        using var reset204 = await reset;
        using var removed = await removal;   // no deadlock: PostgreSQL would have ended one of the two with 40P01

        await AccountApi.AssertEmptyAsync(reset204, HttpStatusCode.NoContent);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        // Both did their work: the member is gone with the only space they had. The grant went with the account by cascade, so the revoker
        // has nothing left to end here and writes no agent.grant_revoked row; account.deleted is the record (spec 0023 → Revocation).
        Assert.False(await InDbAsync(db => db.Memberships.AnyAsync(m => m.UserId == member, TestContext.Current.CancellationToken)));
        Assert.False(await IsLiveAsync(grantId));
        Assert.Equal(0, await InDbAsync(db => db.Users.CountAsync(u => u.Id == member, TestContext.Current.CancellationToken)));
        Assert.True(await InDbAsync(db => db.AuditEvents.AnyAsync(
            e => e.Kind == AuditKinds.AccountDeleted && e.SubjectUserId == member, TestContext.Current.CancellationToken)));
        Assert.False(await InDbAsync(db => db.AuditEvents.AnyAsync(e => e.Kind == AuditKinds.AgentGrantRevoked, TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_company_deletion_and_a_password_reset_of_a_member_with_another_space_at_once_both_finish()
    {
        var (company, _, admin) = await PersonAsync("boss@acme.test");
        var member = await AddMemberAsync(company, "member@acme.test", "user");
        await SetMemberRoleAsync(member, await AddRoleAsync(company, "Readers", "reports:read"));
        await PersonalSpaceAsync(member);   // a keeper: the account outlives the company, so the grant is ended by the revoker
        var grantId = (await TokensAsync(await CodeAsync(await SessionApi.LoginAsync(Client, "member@acme.test", UserPassword), company))).GrantId;
        var authorizationId = await InDbAsync(db => db.AgentGrants.Where(g => g.Id == grantId).Select(g => g.AuthorizationId)
            .SingleAsync(TestContext.Current.CancellationToken));

        // The reset holds the account row and the tokens and waits before it revokes the person's authorizations.
        _authorizationRevoke.Arm();
        var reset = await StartResetAsync("member@acme.test");
        await _authorizationRevoke.Reached;
        // The deletion ends the member's grant after the account step: it takes the tokens first, so it waits there and holds no authorization
        // the reset needs next.
        var deletion = OrgApi.Delete(Client, admin.AccessToken, new { name = "Acme boss@acme.test", password = UserPassword });
        await HeldLock.WaitForWaitersAsync(Factory, 1, deletion);
        _authorizationRevoke.Release();

        using var reset204 = await reset;
        using var deleted = await deletion;   // no deadlock: PostgreSQL would have ended one of the two with 40P01

        await AccountApi.AssertEmptyAsync(reset204, HttpStatusCode.NoContent);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.False(await InDbAsync(db => db.Companies.AnyAsync(c => c.Id == company, TestContext.Current.CancellationToken)));
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(g => g.Id == grantId, TestContext.Current.CancellationToken)));
        // What only RevokeInCompanyAsync leaves behind: the person survives, so the grant row cascaded away with the company, but its audit
        // row and the revoked authorization stay.
        var audit = await InDbAsync(db => db.AuditEvents.AsNoTracking()
            .SingleAsync(e => e.Kind == AuditKinds.AgentGrantRevoked && e.OrgId == company, TestContext.Current.CancellationToken));
        Assert.Equal(member, audit.SubjectUserId);
        Assert.Contains(AgentGrant.ReasonMembershipEnded, audit.Details, StringComparison.Ordinal);
        Assert.Contains(grantId.ToString(), audit.Details, StringComparison.Ordinal);
        Assert.Equal("revoked", await InDbAsync(db => db.Database
            .SqlQuery<string>($"""SELECT "Status" AS "Value" FROM "OpenIddictAuthorizations" WHERE "Id" = {authorizationId}""")
            .SingleAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task The_pruner_of_an_unredeemed_grant_and_a_removal_of_its_member_at_once_both_finish()
    {
        var (company, _, admin) = await PersonAsync("boss@acme.test");
        var member = await AddMemberAsync(company, "member@acme.test", "user");
        await SetMemberRoleAsync(member, await AddRoleAsync(company, "Readers", "reports:read"));
        await PersonalSpaceAsync(member);   // a keeper: the account outlives the company membership, so the revoker has the grant to end
        var coded = await CodeAsync(await SessionApi.LoginAsync(Client, "member@acme.test", UserPassword), company);   // never redeemed
        Clock.Advance(Auth.Server.Agents.AgentGrantDefaults.UnredeemedLifetime + TimeSpan.FromMinutes(1));
        var boss = await SessionApi.LoginAsync(Client, "boss@acme.test", UserPassword);

        // The pruner holds the stale grant's row (the revoker's first lock) and waits before it deletes the code's token.
        _tokenDelete.Arm();
        var pruning = RunAgentPrunerAsync();
        await _tokenDelete.Reached;
        // The removal updates the same grant first, so it waits there and holds no token or authorization the pruner needs next.
        var removal = SendAsync(HttpMethod.Delete, $"/auth/org/members/{member}", boss.AccessToken, boss.RefreshToken);
        await HeldLock.WaitForWaitersAsync(Factory, 1, removal);
        _tokenDelete.Release();

        var pruned = await pruning;
        using var removed = await removal;   // no deadlock: PostgreSQL would have ended one of the two with 40P01

        Assert.Equal(1, pruned.Unredeemed);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.False(await InDbAsync(db => db.Memberships.AnyAsync(m => m.UserId == member && m.CompanyId == company, TestContext.Current.CancellationToken)));
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
        Assert.NotEmpty(coded.Code);
    }

    [Fact]
    public async Task The_pruner_of_an_unredeemed_grant_and_the_deletion_of_its_account_at_once_both_finish()
    {
        var (company, _, _) = await PersonAsync("boss@acme.test");
        var member = await AddMemberAsync(company, "member@acme.test", "user");   // no other space: the removal deletes the account
        await SetMemberRoleAsync(member, await AddRoleAsync(company, "Readers", "reports:read"));
        await CodeAsync(await SessionApi.LoginAsync(Client, "member@acme.test", UserPassword), company);   // never redeemed
        Clock.Advance(Auth.Server.Agents.AgentGrantDefaults.UnredeemedLifetime + TimeSpan.FromMinutes(1));
        var boss = await SessionApi.LoginAsync(Client, "boss@acme.test", UserPassword);

        // The pruner holds the stale grant's row and waits before it deletes the code's token.
        _tokenDelete.Arm();
        var pruning = RunAgentPrunerAsync();
        await _tokenDelete.Reached;
        // The account deletion takes the grant rows before the tokens, so it waits at the grant and holds no token or authorization.
        // With tokens, then authorizations first, it would hold them and the pruner's delete would wait on it: a deadlock.
        var removal = SendAsync(HttpMethod.Delete, $"/auth/org/members/{member}", boss.AccessToken, boss.RefreshToken);
        await HeldLock.WaitForWaitersAsync(Factory, 1, removal);
        _tokenDelete.Release();

        await pruning;
        using var removed = await removal;   // no deadlock: PostgreSQL would have ended one of the two with 40P01

        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(0, await InDbAsync(db => db.Users.CountAsync(u => u.Id == member, TestContext.Current.CancellationToken)));
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task The_token_pruner_of_an_ended_agent_authorization_and_the_deletion_of_its_account_at_once_both_finish()
    {
        var (company, _, _) = await PersonAsync("boss@acme.test");
        var member = await AddMemberAsync(company, "member@acme.test", "user");   // no other space: the removal deletes the account
        await SetMemberRoleAsync(member, await AddRoleAsync(company, "Readers", "reports:read"));
        var session = await SessionApi.LoginAsync(Client, "member@acme.test", UserPassword);
        var tokens = await TokensAsync(await CodeAsync(session, company));
        using (var revoked = await SendAsync(HttpMethod.Delete, $"/auth/account/agents/{tokens.GrantId}", session.AccessToken, session.RefreshToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        }

        Clock.Advance(TimeSpan.FromDays(15));   // the revoked authorization is now old enough for the token pruner
        var boss = await SessionApi.LoginAsync(Client, "boss@acme.test", UserPassword);

        // The account deletion holds the grant row and waits before it deletes the person's tokens.
        _accountTokenDelete.Arm();
        var removal = SendAsync(HttpMethod.Delete, $"/auth/org/members/{member}", boss.AccessToken, boss.RefreshToken);
        await _accountTokenDelete.Reached;
        // The token pruner locks the same grant row before it lets the library delete the authorization (whose cascade needs that row).
        var pruning = Task.Run(async () =>
        {
            await Factory.Services.GetRequiredService<Auth.Server.Sessions.TokenPruner>().PruneOnceAsync(TestContext.Current.CancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }, TestContext.Current.CancellationToken);
        await HeldLock.WaitForWaitersAsync(Factory, 1, pruning);
        _accountTokenDelete.Release();

        using var pruned = await pruning;
        using var removed = await removal;   // no deadlock: PostgreSQL would have ended one of the two with 40P01

        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(0, await InDbAsync(db => db.Users.CountAsync(u => u.Id == member, TestContext.Current.CancellationToken)));
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task The_token_pruner_never_locks_an_old_agent_grant_that_still_has_a_token()
    {
        var (company, _, session) = await PersonAsync();
        var first = await CodeAsync(session, company);
        var ended = await TokensAsync(first);
        using (var disconnected = await SendAsync(HttpMethod.Delete, $"/auth/account/agents/{ended.GrantId}", session.AccessToken, session.RefreshToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, disconnected.StatusCode);
        }

        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        // Both authorizations and the first one's tokens are older than the sliding window: the first is revoked, so the token prune
        // removes its tokens and the library's pass deletes it; the second stays valid and keeps its live tokens.
        await InDbAsync(db => db.Database.ExecuteSqlRawAsync("""UPDATE "OpenIddictAuthorizations" SET "CreationDate" = "CreationDate" - interval '15 days'""", TestContext.Current.CancellationToken));
        await InDbAsync(db => db.Database.ExecuteSqlRawAsync(
            """UPDATE "OpenIddictTokens" SET "CreationDate" = "CreationDate" - interval '15 days' WHERE "AuthorizationId" IN (SELECT "AuthorizationId" FROM "AgentGrants" WHERE "Id" <> {0})""",
            [tokens.GrantId], TestContext.Current.CancellationToken));

        _authorizationPrune.Arm();
        var pruning = Task.Run(async () =>
        {
            await Factory.Services.GetRequiredService<Auth.Server.Sessions.TokenPruner>().PruneOnceAsync(TestContext.Current.CancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }, TestContext.Current.CancellationToken);
        await _authorizationPrune.Reached;   // the pass holds its locks and waits before the library deletes the authorizations

        // The grant with live tokens is not in the pass's lock set, so its token request finishes while the pass is paused.
        using var refreshed = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);

        _authorizationPrune.Release();
        using var pruned = await pruning;
        Assert.Equal(1, await InDbAsync(db => db.AgentGrants.CountAsync(g => g.Id == tokens.GrantId, TestContext.Current.CancellationToken)));
        Assert.Equal(1, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));   // the first, ended one went with its authorization
    }

    [Fact]
    public async Task The_token_pruner_locks_the_grant_of_an_old_valid_authorization_with_no_token_left()
    {
        // An idle agent whose tokens are gone: the authorization is valid but the library's pass can delete it once a password reset ends it
        // (a status flip that takes no grant lock), so its grant must be held by the pass already.
        var (company, _, session) = await PersonAsync();
        var tokens = await TokensAsync(await CodeAsync(session, company));
        await InDbAsync(db => db.Database.ExecuteSqlRawAsync("""DELETE FROM "OpenIddictTokens" """, TestContext.Current.CancellationToken));
        await InDbAsync(db => db.Database.ExecuteSqlRawAsync("""UPDATE "OpenIddictAuthorizations" SET "CreationDate" = "CreationDate" - interval '15 days'""", TestContext.Current.CancellationToken));

        _authorizationPrune.Arm();
        var pruning = Task.Run(async () =>
        {
            await Factory.Services.GetRequiredService<Auth.Server.Sessions.TokenPruner>().PruneOnceAsync(TestContext.Current.CancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }, TestContext.Current.CancellationToken);
        await _authorizationPrune.Reached;
        // Only a held grant row makes the disconnect wait: this shows the grant is in the pass's lock set.
        var disconnect = SendAsync(HttpMethod.Delete, $"/auth/account/agents/{tokens.GrantId}", session.AccessToken, session.RefreshToken);
        await HeldLock.WaitForWaitersAsync(Factory, 1, disconnect);
        // The status flip of a password reset (it takes no grant lock) lands before the library's delete, which then matches the authorization.
        await InDbAsync(db => db.Database.ExecuteSqlRawAsync("""UPDATE "OpenIddictAuthorizations" SET "Status" = 'revoked' WHERE "Type" = 'permanent'""", TestContext.Current.CancellationToken));
        _authorizationPrune.Release();

        using var pruned = await pruning;
        using var disconnected = await disconnect;
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_disconnect_and_a_password_reset_at_once_both_finish()
    {
        var (company, _, session) = await PersonAsync();
        var tokens = await TokensAsync(await CodeAsync(session, company));

        // The reset holds the person's tokens and waits before it revokes their authorizations.
        _authorizationRevoke.Arm();
        var reset = await StartResetAsync("person@acme.test");
        await _authorizationRevoke.Reached;
        // The revoker takes the tokens first, so it waits there; with the authorization first it would hold the one the reset needs.
        var disconnect = SendAsync(HttpMethod.Delete, $"/auth/account/agents/{tokens.GrantId}", session.AccessToken, session.RefreshToken);
        await HeldLock.WaitForWaitersAsync(Factory, 1, disconnect);
        _authorizationRevoke.Release();

        using var reset204 = await reset;
        using var disconnected = await disconnect;

        await AccountApi.AssertEmptyAsync(reset204, HttpStatusCode.NoContent);
        Assert.Equal(HttpStatusCode.NoContent, disconnected.StatusCode);
        var grant = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(g => g.Id == tokens.GrantId, TestContext.Current.CancellationToken));
        Assert.NotNull(grant.RevokedAt);
        Assert.Equal(AgentGrant.ReasonPerson, grant.RevokedReason);
    }
}
