using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Email;
using Auth.Server.Providers;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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

    [Fact]
    public async Task A_person_removed_and_added_again_after_approval_ends_in_access_denied()
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read");
        var approved = await ApprovedAsync(session, company);
        var role = await InDbAsync(db => db.Memberships.AsNoTracking().Where(m => m.UserId == userId && m.CompanyId == company)
            .Select(m => m.RoleId).SingleAsync(TestContext.Current.CancellationToken));
        await InDbAsync(db => db.Memberships.Where(m => m.CompanyId == company && m.UserId == userId).ExecuteDeleteAsync(TestContext.Current.CancellationToken));
        Clock.Advance(TimeSpan.FromSeconds(5));
        await InDbAsync(async db =>
        {
            db.Memberships.Add(new Membership { UserId = userId, CompanyId = company, RoleId = role, JoinedAt = StorableTime.Now(Clock) });
            return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });

        using var response = await FollowAsync(approved.RedirectTo);

        Assert.Equal("access_denied", AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri)["error"].ToString());
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_password_reset_after_approval_ends_in_access_denied()
    {
        var (company, userId, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        const string token = "a-reset-link-of-the-person";
        await InDbAsync(async db =>
        {
            db.EmailTokens.Add(new EmailToken
            {
                UserId = userId,
                Kind = MailKind.PasswordReset,
                TokenHash = EmailTokens.HashOf(token),
                ExpiresAt = StorableTime.Now(Clock) + TimeSpan.FromHours(1),
            });
            return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });
        using (var reset = await AccountApi.Reset(Client, token, "Fresh-Passw0rd-2"))
        {
            Assert.Equal(System.Net.HttpStatusCode.NoContent, reset.StatusCode);
        }

        using var response = await FollowAsync(approved.RedirectTo);

        Assert.Equal("access_denied", AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri)["error"].ToString());
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_logout_of_the_approving_session_ends_in_access_denied()
    {
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        using (var logout = await SessionApi.Logout(Client, session.RefreshToken))
        {
            Assert.Equal(System.Net.HttpStatusCode.NoContent, logout.StatusCode);
        }

        using var response = await FollowAsync(approved.RedirectTo);

        Assert.Equal("access_denied", AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri)["error"].ToString());
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task An_account_deleted_with_the_company_row_held_does_not_deadlock_the_second_arrival()
    {
        // Member removal holds the company row, then deletes the account, whose cascade needs the request row. The second arrival must not
        // hold the request row while it waits for the company row.
        var (company, userId, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        var (db, transaction) = await HoldCompanyLockAsync(company);

        var following = FollowAsync(approved.RedirectTo);
        await WaitForLockWaitAsync(following);
        await db.Users.Where(u => u.Id == userId).ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        await transaction.CommitAsync(TestContext.Current.CancellationToken);
        await transaction.DisposeAsync();

        using var response = await following;
        Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(response));
        Assert.Equal(0, await InDbAsync(d => d.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task An_approval_in_a_personal_space_does_not_deadlock_with_the_deletion_of_its_account()
    {
        Factory.WithManifest(AuthAppFactory.McpManifest + AuthAppFactory.PrivateBlock);
        var (_, userId, session) = await PersonAsync();
        var personal = await InDbAsync(db => db.Memberships.AsNoTracking()
            .Where(m => m.UserId == userId && db.Companies.Any(c => c.Id == m.CompanyId && c.Kind == CompanyKind.Personal))
            .Select(m => m.CompanyId).SingleAsync(TestContext.Current.CancellationToken));
        var started = await StartAsync();
        // Account deletion's order: the memberships first, then the account (cascade), then the space.
        var scope = Factory.Services.CreateAsyncScope();
        var held = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var transaction = await held.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        _ = await held.Database.SqlQuery<Guid>($"""SELECT "UserId" AS "Value" FROM "Memberships" WHERE "UserId" = {userId} ORDER BY "UserId", "CompanyId" FOR UPDATE""")
            .ToListAsync(TestContext.Current.CancellationToken);

        var approving = ApproveAsync(session, started, personal);
        await WaitForLockWaitAsync(approving);
        await held.Users.Where(u => u.Id == userId).ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        await held.Companies.Where(c => c.Id == personal).ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        await transaction.CommitAsync(TestContext.Current.CancellationToken);
        await transaction.DisposeAsync();
        await scope.DisposeAsync();

        using var response = await approving;
        // Refused with the membership's own answer, never a 500 (a 40P01 deadlock would surface as one).
        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, "no_membership");
        Assert.Equal(0, await InDbAsync(d => d.PendingAgentRequests.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_password_change_after_approval_ends_in_access_denied()
    {
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        using (var changed = await SettingsApi.ChangePassword(Client, session, UserPassword, "Fresh-Passw0rd-2"))
        {
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        }

        using var response = await FollowAsync(approved.RedirectTo);

        Assert.Equal("access_denied", AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri)["error"].ToString());
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_login_unlink_after_approval_ends_in_access_denied()
    {
        var (company, userId, session) = await PersonAsync();
        await InDbAsync(async db =>
        {
            ProviderLogins.Add(db, userId, "google", "100000000000000000077");
            return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });
        using (var confirmed = await SettingsApi.Confirm(Client, session, new { password = UserPassword }))
        {
            Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
        }

        var approved = await ApprovedAsync(session, company);
        using (var unlinked = await SettingsApi.Unlink(Client, session, "google"))
        {
            Assert.Equal(HttpStatusCode.OK, unlinked.StatusCode);
        }

        using var response = await FollowAsync(approved.RedirectTo);

        Assert.Equal("access_denied", AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri)["error"].ToString());
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_session_end_that_commits_while_the_second_arrival_waits_for_the_ticket_row_leaves_no_grant()
    {
        // The arrival read the request as approved, then waits for the row; the deny of a session end commits first. The consume must
        // see the changed decision and refuse, instead of issuing a code on the stale read.
        var (company, userId, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        using var scope = Factory.Services.CreateScope();
        var held = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await using var transaction = await held.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        _ = await held.Database.SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM "PendingAgentRequests" WHERE "UserId" = {userId} FOR UPDATE""")
            .ToListAsync(TestContext.Current.CancellationToken);

        var following = FollowAsync(approved.RedirectTo);
        await WaitForLockWaitAsync(following);
        await held.PendingAgentRequests.Where(r => r.UserId == userId && r.ConsumedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Decision, PendingAgentRequest.Denied), TestContext.Current.CancellationToken);
        await transaction.CommitAsync(TestContext.Current.CancellationToken);

        using var response = await following;
        Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(response));
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
        // The refused consume left the ticket unused: nothing marks it consumed.
        Assert.Equal(0, await InDbAsync(db => db.PendingAgentRequests.CountAsync(r => r.ConsumedAt != null, TestContext.Current.CancellationToken)));
    }
}
