using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;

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
}
