using System.Net;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criteria 17 and 21: a code redemption runs the whole grant check, and a final cause revokes the grant.</summary>
public sealed class AgentCodeRedemptionChecksTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task A_membership_removed_after_the_code_is_invalid_grant_and_ends_the_grant()
    {
        var (company, userId, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        await using (var held = await HeldLock.MembershipRowAsync(Factory, userId, company))
        {
            await held.DeleteMembershipAsync(userId, company);
            await held.ReleaseAsync();
        }

        using var response = await TokenAsync(CodeForm(coded));

        await AssertEndedAsync(response, AgentGrant.ReasonMembershipEnded);
    }

    [Fact]
    public async Task A_membership_removed_and_joined_again_after_the_code_is_invalid_grant_and_ends_the_grant()
    {
        var (company, userId, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        await using (var held = await HeldLock.MembershipRowAsync(Factory, userId, company))
        {
            await held.RemakeMembershipAsync(userId, company);
            await held.ReleaseAsync();
        }

        using var response = await TokenAsync(CodeForm(coded));

        await AssertEndedAsync(response, AgentGrant.ReasonMembershipEnded);
    }

    [Fact]
    public async Task A_company_deleted_after_the_code_is_invalid_grant_and_leaves_no_grant()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        await DeleteCompanyAsync(company);

        using var response = await TokenAsync(CodeForm(coded));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(response));
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));   // cascade from the company
    }

    [Fact]
    public async Task A_password_change_after_the_code_is_invalid_grant_and_leaves_the_grant_unredeemed()
    {
        var (company, userId, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        await InDbAsync(db => db.Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.SecurityStamp, "changed-by-the-test"), TestContext.Current.CancellationToken));

        using var response = await TokenAsync(CodeForm(coded));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(response));
        var grant = await GrantAsync();
        Assert.Null(grant.FirstUsedAt);
        Assert.Null(grant.RevokedAt);   // not a final cause (spec 0023 -> Token endpoint); the real change revokes by subject (Task 16)
    }

    [Fact]
    public async Task A_grant_past_its_expiry_is_invalid_grant_and_ends_the_grant()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        await InDbAsync(db => db.AgentGrants.ExecuteUpdateAsync(
            s => s.SetProperty(g => g.ExpiresAt, Clock.GetUtcNow() - TimeSpan.FromSeconds(1)), TestContext.Current.CancellationToken));

        using var response = await TokenAsync(CodeForm(coded));

        await AssertEndedAsync(response, AgentGrant.ReasonExpired);
    }

    [Fact]
    public async Task A_client_blocked_after_the_token_handler_and_before_the_lock_is_invalid_grant_and_ends_the_grant()
    {
        var (company, userId, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        Task<HttpResponseMessage> pending;
        await using (var held = await HeldLock.AccountRowAsync(Factory, userId))
        {
            pending = TokenAsync(CodeForm(coded));
            await HeldLock.WaitForWaitersAsync(Factory, 1, pending);   // past AgentTokenClientCheck, waiting at the account's key share lock
            await InDbAsync(db => db.AgentClients.ExecuteUpdateAsync(s => s.SetProperty(c => c.BlockedAt, Clock.GetUtcNow()),
                TestContext.Current.CancellationToken));
            await held.ReleaseAsync();
        }

        using var response = await pending;

        await AssertEndedAsync(response, AgentGrant.ReasonClientBlocked);
    }

    private async Task AssertEndedAsync(HttpResponseMessage response, string reason)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(response));
        var grant = await GrantAsync();
        Assert.Null(grant.FirstUsedAt);
        Assert.NotNull(grant.RevokedAt);
        Assert.Equal(reason, grant.RevokedReason);
    }

    private Task<AgentGrant> GrantAsync() =>
        InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken));
}
