using System.Net.Http.Json;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 15: the second arrival.</summary>
public sealed class AgentCodeFlowTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task A_code_reaches_the_client_with_state_and_iss()
    {
        var (company, userId, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);

        using var response = await FollowAsync(approved.RedirectTo);

        var answer = AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri);
        Assert.False(string.IsNullOrEmpty(answer["code"]));
        Assert.Equal("state-1", answer["state"].ToString());
        Assert.Equal("http://localhost:8080/auth", answer["iss"].ToString().TrimEnd('/'));
        Assert.Empty(Browser.BindingCookies);
        var grant = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken));
        Assert.Equal(userId, grant.UserId);
        Assert.Equal(company, grant.CompanyId);
        Assert.Equal(["reports:read"], grant.Permissions);
        Assert.Equal(AuthAppFactory.McpResource, grant.Resource);
        Assert.Null(grant.FirstUsedAt);
        Assert.Equal(Clock.GetUtcNow().AddDays(90), grant.ExpiresAt, TimeSpan.FromSeconds(1));
        var granted = await SingleAsync("agent.consent_granted");
        Assert.Equal(userId, granted.ActorUserId);
        Assert.Equal(company, granted.OrgId);
        Assert.Contains(grant.Id.ToString(), granted.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_authorization_is_permanent_and_the_grant_points_at_it()
    {
        var (company, _, session) = await PersonAsync();
        await CodeAsync(session, company);

        var grant = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken));
        var authorization = await InDbAsync(db => db.Set<OpenIddict.EntityFrameworkCore.Models.OpenIddictEntityFrameworkCoreAuthorization>()
            .AsNoTracking().SingleAsync(a => a.Id == grant.AuthorizationId, TestContext.Current.CancellationToken));
        Assert.Equal("permanent", authorization.Type);
        Assert.Equal("valid", authorization.Status);
    }

    [Fact]
    public async Task A_second_use_of_the_ticket_is_invalid_request_and_issues_nothing()
    {
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        var copy = new AgentBrowser();
        foreach (var (name, value) in Browser.Cookies)
        {
            copy.Set(name, value, "/auth/oauth");
        }

        using var first = await FollowAsync(approved.RedirectTo);
        using var second = await FollowAsync(approved.RedirectTo, copy);

        AgentFlows.ClientAnswerOf(first, approved.Started.Query.RedirectUri);
        Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(second));
        Assert.Equal(1, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task Two_simultaneous_uses_of_the_ticket_issue_one_code()
    {
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        var copy = new AgentBrowser();
        foreach (var (name, value) in Browser.Cookies)
        {
            copy.Set(name, value, "/auth/oauth");
        }

        // Both read the ticket as unused: the first waits for the company lock after consuming it, the second for the consumed row.
        var (db, transaction) = await HoldCompanyLockAsync(company);
        var first = FollowAsync(approved.RedirectTo);
        await WaitForLockWaitAsync(first);
        var second = FollowAsync(approved.RedirectTo, copy);
        await HeldLock.WaitForWaitersAsync(Factory, 2, first);
        await transaction.CommitAsync(TestContext.Current.CancellationToken);
        await transaction.DisposeAsync();

        using var one = await first;
        using var two = await second;
        AgentFlows.ClientAnswerOf(one, approved.Started.Query.RedirectUri);
        Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(two));
        Assert.Equal(1, await InDbAsync(d => d.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
        await db.DisposeAsync();
    }

    [Fact]
    public async Task A_ticket_used_after_two_minutes_is_invalid_request()
    {
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        Clock.Advance(TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1));

        using var response = await FollowAsync(approved.RedirectTo);

        Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(response));
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_ticket_used_without_the_cookie_is_invalid_request()
    {
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);

        using var response = await FollowAsync(approved.RedirectTo, new AgentBrowser());

        Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(response));
    }

    public static TheoryData<string> Changes => ["redirect_uri", "state", "scope", "code_challenge", "resource", "extra_state"];

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task A_ticket_used_with_any_parameter_changed_is_invalid_request(string change)
    {
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        var url = approved.RedirectTo;
        var redirect = change switch
        {
            "redirect_uri" => ChangeParameter(url, "redirect_uri", approved.Started.Query.RedirectUri!.Replace("33418", "33419", StringComparison.Ordinal)),
            "state" => ChangeParameter(url, "state", "state-2"),
            "scope" => ChangeParameter(url, "scope", "reports:read reports:approve openid"),
            "code_challenge" => ChangeParameter(url, "code_challenge", AgentFlows.ChallengeOf("x")),
            "resource" => ChangeParameter(url, "resource", "HTTP://LOCALHOST:8080/mcp"),
            "extra_state" => QueryHelpers.AddQueryString(url, "state", "state-1"),
            _ => throw new ArgumentOutOfRangeException(nameof(change), change, null),
        };
        Assert.NotEqual(url, redirect);

        using var response = await FollowAsync(redirect);

        Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(response));
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_ticket_rebuilt_with_nothing_changed_still_ends_with_a_code()
    {
        // The control of the theory above: ChangeParameter itself changes nothing that SameAs compares.
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        var state = QueryHelpers.ParseQuery(new Uri(approved.RedirectTo).Query)["state"].ToString();

        using var response = await FollowAsync(ChangeParameter(approved.RedirectTo, "state", state));

        Assert.False(string.IsNullOrEmpty(AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri)["code"]));
    }

    /// <summary><paramref name="url"/> with one query parameter set to <paramref name="value"/> in its place (added at the end when absent).</summary>
    private static string ChangeParameter(string url, string name, string value)
    {
        var question = url.IndexOf('?', StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(question < 0 ? "" : url[question..]);
        var pairs = query
            .SelectMany(p => p.Key == name
                ? [KeyValuePair.Create(p.Key, (string?)value)]
                : p.Value.Select(v => KeyValuePair.Create(p.Key, v)))
            .ToList();
        if (!query.ContainsKey(name))
        {
            pairs.Add(KeyValuePair.Create(name, (string?)value));
        }

        return QueryHelpers.AddQueryString(question < 0 ? url : url[..question], pairs);
    }

    [Fact]
    public async Task A_denial_ends_at_the_client_with_access_denied_state_and_iss()
    {
        var (_, _, session) = await PersonAsync();
        var started = await StartAsync();
        using var denied = await DenyAsync(session, started);
        var redirect = (await denied.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(TestContext.Current.CancellationToken))
            .GetProperty("redirect_to").GetString()!;

        using var response = await FollowAsync(redirect);

        var answer = AgentFlows.ClientAnswerOf(response, started.Query.RedirectUri);
        Assert.Equal("access_denied", answer["error"].ToString());
        Assert.Equal("state-1", answer["state"].ToString());
        Assert.False(string.IsNullOrEmpty(answer["iss"]));
        Assert.False(answer.ContainsKey("code"));
        Assert.Empty(Browser.BindingCookies);
    }

    [Fact]
    public async Task A_membership_removed_after_approval_ends_in_access_denied()
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read");
        var approved = await ApprovedAsync(session, company);
        await InDbAsync(db => db.Memberships.Where(m => m.CompanyId == company && m.UserId == userId)
            .ExecuteDeleteAsync(TestContext.Current.CancellationToken));

        using var response = await FollowAsync(approved.RedirectTo);

        Assert.Equal("access_denied", AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri)["error"].ToString());
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_company_deleted_before_the_ticket_ends_in_access_denied()
    {
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        await DeleteCompanyAsync(company);

        using var response = await FollowAsync(approved.RedirectTo);

        Assert.Equal("access_denied", AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri)["error"].ToString());
    }

    [Fact]
    public async Task A_client_blocked_after_approval_is_invalid_client_at_the_consent_url()
    {
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        await InDbAsync(db => db.AgentClients.ExecuteUpdateAsync(s => s.SetProperty(c => c.BlockedAt, Clock.GetUtcNow()),
            TestContext.Current.CancellationToken));

        using var response = await FollowAsync(approved.RedirectTo);

        // The client check of Task 11 runs first, so a blocked client never reaches the client's redirect URI.
        Assert.Equal("invalid_client", AgentFlows.ConsentErrorOf(response));
    }
}
