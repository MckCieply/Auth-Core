using System.Net.Http.Json;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.AspNetCore.WebUtilities;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 25: the six kinds, their actors and details, and no secret in any audit row or column.</summary>
public sealed class AgentAuditTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task A_full_flow_leaves_no_secret_in_any_row()
    {
        var (company, userId, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        var binding = Browser.Cookies[BindingCookies.NameOf(approved.Started.Label)];
        var ticket = QueryHelpers.ParseQuery(new Uri(approved.RedirectTo).Query)["approval"].ToString();
        using var follow = await FollowAsync(approved.RedirectTo);
        var code = AgentFlows.ClientAnswerOf(follow, approved.Started.Query.RedirectUri)["code"].ToString();
        var tokens = await TokensAsync(new Coded(approved.Started, code, company));
        using var refreshed = await RefreshAsync(tokens.RefreshToken, approved.Started.ClientId);
        var next = (await refreshed.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(TestContext.Current.CancellationToken))
            .GetProperty("refresh_token").GetString()!;

        await AssertNoSecretsAsync([approved.Started.Handle, binding, ticket, code, tokens.AccessToken, tokens.RefreshToken, next]);
        await AssertNoColumnHoldsAsync(approved.Started.Handle, binding, ticket, code, tokens.AccessToken, tokens.RefreshToken, next);
        var granted = await SingleAsync("agent.consent_granted");
        Assert.Equal(userId, granted.ActorUserId);
        Assert.Equal(company, granted.OrgId);
        foreach (var key in new[] { "grant_id", "client_id", "client_name", "method", "resource", "permissions" })
        {
            Assert.Contains($"\"{key}\"", granted.Details, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Every_path_leaves_no_handle_or_secret_in_any_audit_row()
    {
        var secrets = await RunEverySecretPathAsync();

        await AssertNoSecretsAsync([.. secrets.InUrls, .. secrets.Never]);
        Assert.NotEmpty(await AuditAsync("agent.consent_denied"));
    }

    [Fact]
    public async Task The_operator_kinds_have_no_actor()
    {
        var client = await RegisterAsync();
        await RunCliAsync("block-client", "--client", client);
        await RunCliAsync("unblock-client", "--client", client);
        await RunCliAsync("add-client", "--name", "Admitted", "--redirect-uri", "http://127.0.0.1/cb");

        foreach (var kind in new[] { "agent_client.added", "agent_client.blocked", "agent_client.unblocked" })
        {
            Assert.Null((await SingleAsync(kind)).ActorUserId);
        }
    }

    [Fact]
    public async Task A_registration_writes_no_audit_row()
    {
        await RegisterAsync();

        Assert.Empty(await AuditAsync("agent_client.added"));
    }
}
