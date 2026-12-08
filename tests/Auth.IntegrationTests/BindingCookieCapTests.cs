using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 13: at most 5 auth_ar_* cookies per browser; auth_rt is never touched.</summary>
public sealed class BindingCookieCapTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task Seven_authorizations_leave_at_most_five_cookies_and_auth_rt_untouched()
    {
        var client = await RegisterAsync();
        Browser.Set("auth_rt", "person-refresh-token", "/auth");
        var labels = new List<string>();

        for (var i = 0; i < 7; i++)
        {
            labels.Add((await StartAsync(Query(client))).Label);
            Clock.Advance(TimeSpan.FromSeconds(1));   // the test clock is frozen: without this the seven rows share one CreatedAt
        }

        Assert.Equal(5, Browser.BindingCookies.Count());
        Assert.Equal(labels[^5..].Select(BindingCookies.NameOf).Order(), Browser.BindingCookies.Order());
        Assert.Equal("person-refresh-token", Browser.Cookies["auth_rt"]);
    }

    [Fact]
    public async Task No_answer_sets_or_deletes_auth_rt()
    {
        var client = await RegisterAsync();
        Browser.Set("auth_rt", "person-refresh-token", "/auth");

        using var response = await AuthorizeAsync(Query(client));

        Assert.DoesNotContain(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("auth_rt=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_cookie_of_an_expired_request_is_deleted()
    {
        var old = await StartAsync();
        Clock.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));

        var fresh = await StartAsync(Query(old.ClientId));

        Assert.Equal([BindingCookies.NameOf(fresh.Label)], Browser.BindingCookies);
    }

    [Fact]
    public async Task A_cookie_with_a_malformed_label_is_deleted()
    {
        Browser.Set("auth_ar_NOT-A-LABEL", "x", "/auth/oauth");

        var started = await StartAsync();

        Assert.Equal([BindingCookies.NameOf(started.Label)], Browser.BindingCookies);
    }

    [Theory]
    [InlineData("/AUTH/OAUTH/AUTHORIZE")]
    [InlineData("/auth/%6Fauth/authorize")]
    [InlineData("/auth/oauth/authorize/")]
    public async Task A_path_that_is_not_spelled_exactly_sets_no_cookie_and_stores_nothing(string path)
    {
        var client = await RegisterAsync();

        using var response = await AuthorizeRawAsync(path + Query(client));

        Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(response));
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Empty(Browser.BindingCookies);
        Assert.Equal(0, await InDbAsync(db => db.PendingAgentRequests.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_request_approved_in_one_tab_still_ends_with_a_code_after_a_new_one_starts()
    {
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);

        await StartAsync(Query(approved.Started.ClientId));
        using var response = await FollowAsync(approved.RedirectTo);

        Assert.False(string.IsNullOrEmpty(AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri)["code"]));
    }

    [Fact]
    public async Task The_cookie_of_a_consumed_ticket_is_deleted_by_the_next_request()
    {
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        var stale = BindingCookies.NameOf(approved.Started.Label);
        var value = Browser.Cookies[stale];
        using (await FollowAsync(approved.RedirectTo))
        {
        }

        Browser.Set(stale, value, "/auth/oauth");   // a browser that kept it
        var fresh = await StartAsync(Query(approved.Started.ClientId));

        Assert.Equal([BindingCookies.NameOf(fresh.Label)], Browser.BindingCookies);
    }
}
