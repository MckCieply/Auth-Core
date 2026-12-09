using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Sessions;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 21: the grant check at refresh. "Not listed" is asserted on the row's liveness (Task 17 adds the lists).</summary>
public sealed class AgentGrantCheckTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task After_a_demotion_the_next_token_lacks_the_permission()
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read", "reports:approve");
        var coded = await CodeAsync(session, company, null, "reports:read", "reports:approve");
        var tokens = await TokensAsync(coded);
        await SetRoleInAsync(userId, company, await AddRoleAsync(company, "Readers", "reports:read"));

        using var response = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);

        Assert.Equal("reports:read", (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
            .GetProperty("scope").GetString());
    }

    [Fact]
    public async Task After_a_promotion_the_next_token_does_not_gain_a_permission_the_grant_lacks()
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read");
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        await SetRoleInAsync(userId, company, await AddRoleAsync(company, "Both", "reports:read", "reports:approve"));

        using var response = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);

        Assert.Equal("reports:read", (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
            .GetProperty("scope").GetString());
    }

    [Fact]
    public async Task A_demotion_to_none_still_issues_a_token_with_no_permissions()
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read");
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        await SetRoleInAsync(userId, company, await AddRoleAsync(company, "None", "templates:manage"));

        using var response = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(string.Empty, body.TryGetProperty("scope", out var scope) ? scope.GetString() : string.Empty);
        var access = body.GetProperty("access_token").GetString()!;
        Assert.Empty(AccessTokens.Array(access, "permissions"));   // still a JSON array, as the contract says
    }

    [Fact]
    public async Task A_sequential_code_replay_ends_the_grant_with_reason_ended_and_one_audit_row()
    {
        var (company, userId, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        Clock.Advance(TimeSpan.FromSeconds(1));

        using (var replay = await TokenAsync(CodeForm(coded)))
        {
            Assert.Equal("invalid_grant", AgentFlows.ErrorOf(replay));
        }

        var grant = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken));
        Assert.NotNull(grant.RevokedAt);
        Assert.Equal(AgentGrant.ReasonEnded, grant.RevokedReason);
        var row = await SingleAsync(Auth.Server.Audit.AuditKinds.AgentGrantRevoked);
        Assert.Equal(userId, row.SubjectUserId);
        Assert.Equal(company, row.OrgId);
        Assert.Contains(tokens.GrantId.ToString(), row.Details, StringComparison.Ordinal);
        Assert.Equal(AgentGrant.ReasonEnded, JsonDocument.Parse(row.Details!).RootElement.GetProperty("reason").GetString());

        // The pruner finds the grant already ended and adds no second row.
        await RunAgentPrunerAsync();
        Assert.Single(await AuditAsync(Auth.Server.Audit.AuditKinds.AgentGrantRevoked));
    }

    public static TheoryData<string> Endings =>
        ["member_removed", "password_changed", "password_reset", "refresh_reused", "code_redeemed_twice", "expired", "company_deleted"];

    [Theory]
    [MemberData(nameof(Endings))]
    public async Task A_refresh_after_an_ending_is_invalid_grant_and_the_grant_is_not_live(string ending)
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read");
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        var refresh = tokens.RefreshToken;
        switch (ending)
        {
            case "member_removed":
                await RemoveMemberThroughTheServiceAsync(company, userId);
                break;
            case "password_changed":
                await ChangePasswordAsync(session);
                break;
            case "password_reset":
                await ResetPasswordAsync("member@acme.test");
                break;
            case "refresh_reused":
                using (await RefreshAsync(refresh, coded.Started.ClientId)) { }
                Clock.Advance(SessionPolicy.ReuseLeeway + TimeSpan.FromSeconds(1));
                using (await RefreshAsync(refresh, coded.Started.ClientId)) { }
                break;
            case "code_redeemed_twice":
                using (await TokenAsync(CodeForm(coded))) { }
                break;
            case "expired":
                for (var day = 0; day < 91; day += 13)
                {
                    Clock.Advance(TimeSpan.FromDays(13));
                    using var step = await RefreshAsync(refresh, coded.Started.ClientId);
                    if (step.StatusCode != HttpStatusCode.OK)
                    {
                        break;
                    }

                    refresh = (await step.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
                        .GetProperty("refresh_token").GetString()!;
                }

                break;
            default:
                await DeleteCompanyThroughTheServiceAsync(company, "Acme member@acme.test");
                break;
        }

        using var response = await RefreshAsync(refresh, coded.Started.ClientId);

        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(response));
        Assert.False(await IsLiveAsync(tokens.GrantId));
    }

    [Fact]
    public async Task A_refresh_of_a_blocked_client_is_invalid_client_and_the_grant_is_not_ended_by_it()
    {
        var (company, _, session) = await PersonAsync("member@acme.test", "reports:read");
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        await InDbAsync(db => db.AgentClients.ExecuteUpdateAsync(s => s.SetProperty(c => c.BlockedAt, Clock.GetUtcNow()),
            TestContext.Current.CancellationToken));

        using var response = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);

        // A blocked client is refused as invalid_client before the grant check (AgentTokenClientCheck, as A_blocked_client_is_invalid_client
        // pins for a code). The grants of a blocked client end through the block-client command (Task 18, AgentClientCliTests).
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("invalid_client", AgentFlows.ErrorOf(response));
        Assert.True(await IsLiveAsync(tokens.GrantId));   // only the command ends them: the refusal alone writes nothing to the grant
    }
}
