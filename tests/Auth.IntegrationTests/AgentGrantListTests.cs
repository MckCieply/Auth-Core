using System.Net;
using Auth.IntegrationTests.Infrastructure;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 22.</summary>
public sealed class AgentGrantListTests : AgentTestBase
{
    public AgentGrantListTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        // A personal space holds what the manifest's private block gives it; the grants of this class are also made in one.
        Factory.WithManifest(AuthAppFactory.DefaultManifest + AuthAppFactory.McpBlock() + AuthAppFactory.PrivateBlock);
    }

    [Fact]
    public async Task The_account_list_shows_live_grants_across_companies_newest_first()
    {
        var (company, userId, session) = await PersonAsync();
        var personal = await PersonalSpaceAsync(userId);
        var first = await TokensAsync(await CodeAsync(session, company));
        Clock.Advance(TimeSpan.FromMinutes(1));
        var second = await TokensAsync(await CodeAsync(session, personal));
        await CodeAsync(session, company);   // approved, never redeemed: not listed

        var agents = await AgentsAsync(session, "/auth/account/agents");

        Assert.Equal([second.GrantId.ToString(), first.GrantId.ToString()], agents.Select(a => a.GetProperty("id").GetString()));
        var item = agents[1];
        Assert.Equal(["client", "created_at", "expires_at", "id", "last_used_at", "org_id", "org_name", "permissions", "resource"],
            item.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["id", "method", "name", "verified_host"],
            item.GetProperty("client").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["reports:read"], item.GetProperty("permissions").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task The_org_list_needs_members_manage_and_shows_the_member()
    {
        var (company, _, admin) = await PersonAsync("boss@acme.test");
        var member = await AddMemberAsync(company, "member@acme.test", "user");
        await SetMemberRoleAsync(member, await AddRoleAsync(company, "Readers", "reports:read"));
        var memberSession = await SessionApi.LoginAsync(Client, "member@acme.test", UserPassword);
        await TokensAsync(await CodeAsync(memberSession, company));

        var agents = await AgentsAsync(admin, "/auth/org/agents");
        using var refused = await SendAsync(HttpMethod.Get, "/auth/org/agents", memberSession.AccessToken, memberSession.RefreshToken);

        var item = Assert.Single(agents);
        Assert.Equal("member@acme.test", item.GetProperty("member").GetProperty("email").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    [Fact]
    public async Task The_org_list_in_a_personal_space_is_forbidden()
    {
        var (_, userId, session) = await PersonAsync();
        var personal = await SessionApi.SwitchOk(Client, session.RefreshToken, await PersonalSpaceAsync(userId));

        using var response = await SendAsync(HttpMethod.Get, "/auth/org/agents", personal.AccessToken, personal.RefreshToken);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task The_org_list_never_shows_another_companys_grant()
    {
        var (_, _, first) = await PersonAsync("first@acme.test");
        var (other, _, second) = await PersonAsync("second@acme.test");
        await TokensAsync(await CodeAsync(second, other));

        Assert.Empty(await AgentsAsync(first, "/auth/org/agents"));
    }
}
