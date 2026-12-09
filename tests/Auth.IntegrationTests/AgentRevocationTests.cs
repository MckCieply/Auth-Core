using System.Net;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.EntityFrameworkCore.Models;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 23: DELETE, member removal and company deletion.</summary>
public sealed class AgentRevocationTests : AgentTestBase
{
    private readonly StatementPause _pause = new("SELECT * FROM \"AgentGrants\" WHERE \"Id\"");

    public AgentRevocationTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        Factory.WithServices(services => services.ConfigureDbContext<AuthDbContext>(options => options.AddInterceptors(_pause)));
    }

    [Fact]
    public async Task The_person_disconnects_an_agent()
    {
        var (company, userId, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);

        using var response = await SendAsync(HttpMethod.Delete, $"/auth/account/agents/{tokens.GrantId}", session.AccessToken, session.RefreshToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var refresh = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(refresh));
        var row = await SingleAsync("agent.grant_revoked");
        Assert.Equal(userId, row.ActorUserId);
        Assert.Contains("\"person\"", row.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_admin_disconnects_a_members_agent()
    {
        var (company, adminId, admin) = await PersonAsync("boss@acme.test");
        var member = await AddMemberAsync(company, "member@acme.test", "user");
        await SetMemberRoleAsync(member, await AddRoleAsync(company, "Readers", "reports:read"));
        var memberSession = await SessionApi.LoginAsync(Client, "member@acme.test", UserPassword);
        var tokens = await TokensAsync(await CodeAsync(memberSession, company));

        using var response = await SendAsync(HttpMethod.Delete, $"/auth/org/agents/{tokens.GrantId}", admin.AccessToken, admin.RefreshToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var row = await SingleAsync("agent.grant_revoked");
        Assert.Equal(adminId, row.ActorUserId);
        Assert.Contains("\"admin\"", row.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_member_without_members_manage_cannot_disconnect_an_agent_of_the_company()
    {
        var (company, _, _) = await PersonAsync("boss@acme.test");
        var member = await AddMemberAsync(company, "member@acme.test", "user");
        await SetMemberRoleAsync(member, await AddRoleAsync(company, "Readers", "reports:read"));
        var other = await AddMemberAsync(company, "other@acme.test", "user");
        await SetMemberRoleAsync(other, await AddRoleAsync(company, "Also readers", "reports:read"));
        var memberSession = await SessionApi.LoginAsync(Client, "member@acme.test", UserPassword);
        var tokens = await TokensAsync(await CodeAsync(await SessionApi.LoginAsync(Client, "other@acme.test", UserPassword), company));

        using var response = await SendAsync(HttpMethod.Delete, $"/auth/org/agents/{tokens.GrantId}", memberSession.AccessToken, memberSession.RefreshToken);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, "forbidden");
        Assert.True(await IsLiveAsync(tokens.GrantId));
    }

    [Fact]
    public async Task The_org_disconnect_in_a_personal_space_is_forbidden()
    {
        var (company, userId, session) = await PersonAsync();
        var tokens = await TokensAsync(await CodeAsync(session, company));
        var personal = await SessionApi.SwitchOk(Client, session.RefreshToken, await PersonalSpaceAsync(userId));

        using var response = await SendAsync(HttpMethod.Delete, $"/auth/org/agents/{tokens.GrantId}", personal.AccessToken, personal.RefreshToken);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, "forbidden");
        Assert.True(await IsLiveAsync(tokens.GrantId));
    }

    [Fact]
    public async Task A_second_disconnect_of_the_same_grant_is_404()
    {
        var (company, _, session) = await PersonAsync();
        var tokens = await TokensAsync(await CodeAsync(session, company));
        using (var first = await SendAsync(HttpMethod.Delete, $"/auth/account/agents/{tokens.GrantId}", session.AccessToken, session.RefreshToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        }

        using var second = await SendAsync(HttpMethod.Delete, $"/auth/account/agents/{tokens.GrantId}", session.AccessToken, session.RefreshToken);

        await TenancyApi.AssertErrorAsync(second, HttpStatusCode.NotFound, "not_found");
    }

    [Fact]
    public async Task Another_persons_grant_and_another_companys_grant_are_404()
    {
        var (_, _, first) = await PersonAsync("first@acme.test");
        var (other, _, second) = await PersonAsync("second@acme.test");
        var theirs = await TokensAsync(await CodeAsync(second, other));

        using var mine = await SendAsync(HttpMethod.Delete, $"/auth/account/agents/{theirs.GrantId}", first.AccessToken, first.RefreshToken);
        using var org = await SendAsync(HttpMethod.Delete, $"/auth/org/agents/{theirs.GrantId}", first.AccessToken, first.RefreshToken);

        await TenancyApi.AssertErrorAsync(mine, HttpStatusCode.NotFound, "not_found");
        await TenancyApi.AssertErrorAsync(org, HttpStatusCode.NotFound, "not_found");
    }

    [Fact]
    public async Task Removing_a_member_ends_their_grants_in_the_same_transaction()
    {
        var (company, adminId, admin) = await PersonAsync("boss@acme.test");
        var member = await AddMemberAsync(company, "member@acme.test", "user");
        await SetMemberRoleAsync(member, await AddRoleAsync(company, "Readers", "reports:read"));
        await PersonalSpaceAsync(member);   // the account outlives the removal, so its grant row stays to be read
        var tokens = await TokensAsync(await CodeAsync(await SessionApi.LoginAsync(Client, "member@acme.test", UserPassword), company));

        using var removed = await SendAsync(HttpMethod.Delete, $"/auth/org/members/{member}", admin.AccessToken, admin.RefreshToken);

        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        var grant = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(g => g.Id == tokens.GrantId, TestContext.Current.CancellationToken));
        Assert.Equal(AgentGrant.ReasonMembershipEnded, grant.RevokedReason);
        Assert.Equal(adminId, (await SingleAsync("agent.grant_revoked")).ActorUserId);
    }

    [Fact]
    public async Task Deleting_a_company_ends_every_grant_in_it()
    {
        var (company, userId, session) = await PersonAsync();
        await PersonalSpaceAsync(userId);   // the account outlives the company, and with it the authorization
        var tokens = await TokensAsync(await CodeAsync(session, company));
        var authorizationId = await InDbAsync(db => db.AgentGrants.Where(g => g.Id == tokens.GrantId).Select(g => g.AuthorizationId)
            .SingleAsync(TestContext.Current.CancellationToken));

        await DeleteCompanyThroughTheServiceAsync(company, "Acme person@acme.test");

        var row = await SingleAsync("agent.grant_revoked");
        Assert.Equal(company, row.OrgId);
        Assert.Equal(userId, row.SubjectUserId);
        Assert.Contains("\"membership_ended\"", row.Details, StringComparison.Ordinal);
        Assert.Contains(tokens.GrantId.ToString(), row.Details, StringComparison.Ordinal);
        // The authorization outlives the cascade of the grant row; it must be revoked, never left valid with no grant.
        Assert.Equal("revoked", await InDbAsync(db => db.Set<OpenIddictEntityFrameworkCoreAuthorization>()
            .Where(a => a.Id == authorizationId).Select(a => a.Status).SingleAsync(TestContext.Current.CancellationToken)));
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));   // cascade from the company
    }

    [Fact]
    public async Task A_refresh_and_a_member_removal_at_once_both_finish_and_the_grant_ends()
    {
        var (company, _, admin) = await PersonAsync("boss@acme.test");
        var member = await AddMemberAsync(company, "member@acme.test", "user");
        await SetMemberRoleAsync(member, await AddRoleAsync(company, "Readers", "reports:read"));
        await PersonalSpaceAsync(member);
        var coded = await CodeAsync(await SessionApi.LoginAsync(Client, "member@acme.test", UserPassword), company);
        var tokens = await TokensAsync(coded);

        // The refresh holds the membership (key share) and the client row (share), and waits before it locks the grant row.
        _pause.Arm();
        var refresh = RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);
        await _pause.Reached;
        // The removal takes the company lock, then waits at the membership delete behind the refresh's key share.
        var removal = SendAsync(HttpMethod.Delete, $"/auth/org/members/{member}", admin.AccessToken, admin.RefreshToken);
        await HeldLock.WaitForWaitersAsync(Factory, 1, removal);
        _pause.Release();

        using var refreshed = await refresh;
        using var removed = await removal;   // no deadlock: PostgreSQL would have ended one of the two with 40P01

        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);   // it ran under the membership before the removal could delete it
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        var grant = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(g => g.Id == tokens.GrantId, TestContext.Current.CancellationToken));
        Assert.Equal(AgentGrant.ReasonMembershipEnded, grant.RevokedReason);
    }
}
