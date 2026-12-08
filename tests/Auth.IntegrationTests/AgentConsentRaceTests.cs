using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 16: a demotion between approval and the ticket's use.</summary>
public sealed class AgentConsentRaceTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task A_demotion_after_approval_issues_the_remaining_permissions()
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read", "reports:approve");
        var approved = await ApprovedAsync(session, company, null, "reports:read", "reports:approve");
        await SetRoleInAsync(userId, company, await AddRoleAsync(company, "Readers", "reports:read"));

        using var response = await FollowAsync(approved.RedirectTo);

        AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri);
        Assert.Equal(["reports:read"], (await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken))).Permissions);
    }

    [Fact]
    public async Task A_demotion_to_none_of_them_ends_in_access_denied()
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read");
        var approved = await ApprovedAsync(session, company);
        await SetRoleInAsync(userId, company, await AddRoleAsync(company, "Nothing", "templates:manage"));

        using var response = await FollowAsync(approved.RedirectTo);

        Assert.Equal("access_denied", AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri)["error"].ToString());
    }

    [Fact]
    public async Task A_demotion_committed_while_the_issuance_waits_for_the_lock_is_seen()
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read", "reports:approve");
        var approved = await ApprovedAsync(session, company, null, "reports:read", "reports:approve");
        var readers = await AddRoleAsync(company, "Readers", "reports:read");
        var (db, transaction) = await HoldCompanyLockAsync(company);

        var following = FollowAsync(approved.RedirectTo);
        await WaitForLockWaitAsync(following);
        await db.Memberships.Where(m => m.CompanyId == company && m.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.RoleId, readers), TestContext.Current.CancellationToken);
        await transaction.CommitAsync(TestContext.Current.CancellationToken);
        await transaction.DisposeAsync();

        using var response = await following;
        AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri);
        Assert.Equal(["reports:read"], (await InDbAsync(db2 => db2.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken))).Permissions);
    }

    [Fact]
    public async Task A_code_is_issued_in_a_personal_space_under_its_lock_order()
    {
        Factory.WithManifest(AuthAppFactory.McpManifest + AuthAppFactory.PrivateBlock);
        var (_, userId, session) = await PersonAsync();
        var personal = await InDbAsync(db => db.Memberships.AsNoTracking()
            .Where(m => m.UserId == userId && db.Companies.Any(c => c.Id == m.CompanyId && c.Kind == Auth.Infrastructure.Persistence.CompanyKind.Personal))
            .Select(m => m.CompanyId).SingleAsync(TestContext.Current.CancellationToken));
        var approved = await ApprovedAsync(session, personal);

        using var response = await FollowAsync(approved.RedirectTo);

        AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri);
        Assert.Equal(personal, (await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken))).CompanyId);
    }

    [Fact]
    public async Task A_personal_space_account_deleted_before_the_ticket_ends_with_no_code()
    {
        Factory.WithManifest(AuthAppFactory.McpManifest + AuthAppFactory.PrivateBlock);
        var (_, userId, session) = await PersonAsync();
        var personal = await InDbAsync(db => db.Memberships.AsNoTracking()
            .Where(m => m.UserId == userId && db.Companies.Any(c => c.Id == m.CompanyId && c.Kind == Auth.Infrastructure.Persistence.CompanyKind.Personal))
            .Select(m => m.CompanyId).SingleAsync(TestContext.Current.CancellationToken));
        var approved = await ApprovedAsync(session, personal);
        await InDbAsync(db => db.Users.Where(u => u.Id == userId).ExecuteDeleteAsync(TestContext.Current.CancellationToken));

        using var response = await FollowAsync(approved.RedirectTo);

        Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(response));
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }
}
