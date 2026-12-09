using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Auth.Server.Audit;
using Auth.Server.Sessions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using OpenIddict.EntityFrameworkCore.Models;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 20: refresh rotation, reuse, and the person flows refusing an agent's refresh token.</summary>
public sealed class AgentRefreshTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task Three_refreshes_rotate_and_keep_the_grants_authorization()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        var refresh = tokens.RefreshToken;
        var before = await InDbAsync(db => db.Set<OpenIddictEntityFrameworkCoreAuthorization>()
            .CountAsync(TestContext.Current.CancellationToken));

        for (var i = 0; i < 3; i++)
        {
            using var response = await RefreshAsync(refresh, coded.Started.ClientId);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var next = (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
                .GetProperty("refresh_token").GetString()!;
            Assert.NotEqual(refresh, next);
            refresh = next;
        }

        var grant = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken));
        var subject = grant.UserId.ToString();
        var clientId = coded.Started.ClientId;
        var tokenRows = await InDbAsync(db => db.Set<OpenIddictEntityFrameworkCoreToken>().AsNoTracking()
            .Where(t => t.Type == OpenIddictConstants.TokenTypeIdentifiers.RefreshToken && t.Subject == subject && t.Application!.ClientId == clientId)
            .Select(t => t.Authorization!.Id).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(4, tokenRows.Count);   // the first refresh token and the three rotated ones
        Assert.Equal([grant.AuthorizationId], tokenRows.Distinct());
        Assert.Equal(before, await InDbAsync(db => db.Set<OpenIddictEntityFrameworkCoreAuthorization>()
            .CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task Reuse_after_the_leeway_revokes_the_grant_and_records_the_grants_company()
    {
        // The person signs in to their first company and approves the agent in a second one joined later, so the grant's company and
        // the sign-in space differ (ReadSignInSpaceAsync puts a chosen membership first, then the earliest joined).
        var (signedIn, userId, session) = await PersonAsync();
        var company = await CreateCompanyAsync("Second");
        await AddLaterMembershipAsync(userId, company, "admin");
        // The membership joins an hour later; a membership newer than the approval ends the grant at the second arrival, so the
        // clock moves past it and the person signs in again (the sign-in space is still the first company).
        Clock.Advance(TimeSpan.FromHours(2));
        session = await SessionApi.LoginAsync(Client, "person@acme.test", UserPassword);
        Assert.Equal(signedIn, (await TenantOfAsync(userId)).CompanyId);
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        using (await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId))
        {
        }

        Clock.Advance(SessionPolicy.ReuseLeeway + TimeSpan.FromSeconds(1));
        using var reuse = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);

        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(reuse));
        Assert.False(await IsLiveAsync(tokens.GrantId));
        var row = await SingleAsync("refresh.reuse_detected");
        Assert.Equal(company, row.OrgId);
        Assert.NotEqual(signedIn, row.OrgId);
        Assert.Equal(userId, row.SubjectUserId);
        Assert.Contains(tokens.GrantId.ToString(), row.Details, StringComparison.Ordinal);
        Assert.Contains(coded.Started.ClientId, row.Details, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/auth/refresh")]
    [InlineData("/auth/switch")]
    public async Task An_agents_refresh_token_as_auth_rt_gets_the_unknown_cookie_answer(string path)
    {
        var (company, _, session) = await PersonAsync();
        var tokens = await TokensAsync(await CodeAsync(session, company));

        using var agent = await SendWithCookieAsync(path, tokens.RefreshToken, company);
        using var unknown = await SendWithCookieAsync(path, "unknown-refresh-token", company);

        Assert.Equal(unknown.StatusCode, agent.StatusCode);
        Assert.Equal(await unknown.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            await agent.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(unknown.Headers.Contains("Set-Cookie"), agent.Headers.Contains("Set-Cookie"));
    }

    // Review of Task 6, Minor 1 (carried here by ruling T6-carry): guards 2 and 3 read one signal, the application id on the stored token. (/auth/me with
    // an agent token needs no test of its own: a real agent token carries no confirmation, so only the re-owned token of AgentCookieGuardTests can show guard 2.)
    // These two use the refresh token of a real code exchange, so a token endpoint that stopped giving its tokens an application would fail them.
    [Fact]
    public async Task The_stored_row_of_an_agents_refresh_token_names_its_client()
    {
        var (company, _, session) = await PersonAsync();
        var tokens = await TokensAsync(await CodeAsync(session, company));

        using var scope = Factory.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
        var stored = await manager.FindByReferenceIdAsync(tokens.RefreshToken, TestContext.Current.CancellationToken);

        Assert.NotNull(stored);
        Assert.True(await AgentClaims.IsAgentTokenAsync(manager, stored, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_logout_with_an_agents_refresh_token_is_the_unknown_cookie_answer_and_ends_no_grant()
    {
        var (company, _, session) = await PersonAsync();
        var tokens = await TokensAsync(await CodeAsync(session, company));
        var logoutsBefore = await InDbAsync(db => db.AuditEvents.CountAsync(e => e.Kind == AuditKinds.Logout, TestContext.Current.CancellationToken));

        using var agent = await SessionApi.Logout(Client, tokens.RefreshToken);
        using var unknown = await SessionApi.Logout(Client, "unknown-refresh-token");

        Assert.Equal(unknown.StatusCode, agent.StatusCode);
        Assert.Equal(await unknown.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            await agent.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(unknown.Headers.GetValues("Set-Cookie"), agent.Headers.GetValues("Set-Cookie"));
        Assert.Equal(unknown.Headers.CacheControl?.ToString(), agent.Headers.CacheControl?.ToString());
        Assert.True(await IsLiveAsync(tokens.GrantId));
        Assert.Equal(logoutsBefore, await InDbAsync(db => db.AuditEvents.CountAsync(e => e.Kind == AuditKinds.Logout, TestContext.Current.CancellationToken)));
    }

    private async Task<HttpResponseMessage> SendWithCookieAsync(string path, string refreshToken, Guid company)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = path.EndsWith("switch", StringComparison.Ordinal) ? JsonContent.Create(new { org_id = company.ToString() }) : null,
        };
        request.Headers.TryAddWithoutValidation("Cookie", $"{SessionApi.CookieName}={refreshToken}");
        return await Client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
