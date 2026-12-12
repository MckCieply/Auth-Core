using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, amendment A11: what a token drops is written back to the grant, and never comes back to that grant.</summary>
public sealed class AgentGrantNeverWidensTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    private const string Narrow = "permissions: [reports:read, templates:manage]\ndefault_roles:\n  admin: [\"*\"]\n  user: [reports:read]\n\nmcp:\n  enabled: true\n";

    private void UseManifest(string yaml) => Holder.Set(ManifestParser.Parse(yaml).Manifest!, null);

    private void UseFullManifest() => UseManifest(AuthAppFactory.McpManifest);

    private async Task<string[]> StoredAsync(Guid grantId) =>
        await InDbAsync(db => db.AgentGrants.AsNoTracking().Where(g => g.Id == grantId).Select(g => g.Permissions).SingleAsync(TestContext.Current.CancellationToken));

    private static async Task<(string Scope, string Refresh)> AnswerAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return (body.TryGetProperty("scope", out var scope) ? scope.GetString() ?? "" : "", body.GetProperty("refresh_token").GetString()!);
    }

    [Fact]
    public async Task A_permission_the_manifest_drops_is_written_off_the_grant_and_stays_off_when_the_manifest_restores_it()
    {
        var (company, _, session) = await PersonAsync("member@acme.test", "reports:read", "reports:approve");
        var coded = await CodeAsync(session, company, null, "reports:read", "reports:approve");
        var tokens = await TokensAsync(coded);
        Assert.Equal(["reports:approve", "reports:read"], (await StoredAsync(tokens.GrantId)).Order(StringComparer.Ordinal));

        UseManifest(Narrow);
        using var narrowed = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);
        var (scope, refresh) = await AnswerAsync(narrowed);
        Assert.Equal("reports:read", scope);
        Assert.Equal(["reports:read"], await StoredAsync(tokens.GrantId));

        UseFullManifest();
        using var restored = await RefreshAsync(refresh, coded.Started.ClientId);
        var (after, _) = await AnswerAsync(restored);
        Assert.Equal("reports:read", after);
        Assert.Equal(["reports:read"], await StoredAsync(tokens.GrantId));
    }

    [Fact]
    public async Task A_demotion_then_a_promotion_of_the_person_leaves_the_grant_narrow()
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read", "reports:approve");
        var coded = await CodeAsync(session, company, null, "reports:read", "reports:approve");
        var tokens = await TokensAsync(coded);

        await SetRoleInAsync(userId, company, await AddRoleAsync(company, "Readers", "reports:read"));
        using var demoted = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);
        var (scope, refresh) = await AnswerAsync(demoted);
        Assert.Equal("reports:read", scope);
        Assert.Equal(["reports:read"], await StoredAsync(tokens.GrantId));

        await SetRoleInAsync(userId, company, await AddRoleAsync(company, "Both", "reports:read", "reports:approve"));
        using var promoted = await RefreshAsync(refresh, coded.Started.ClientId);
        var (after, _) = await AnswerAsync(promoted);
        Assert.Equal("reports:read", after);
        Assert.Equal(["reports:read"], await StoredAsync(tokens.GrantId));
    }

    [Fact]
    public async Task A_new_approval_gives_the_permission_back()
    {
        var (company, _, session) = await PersonAsync("member@acme.test", "reports:read", "reports:approve");
        var coded = await CodeAsync(session, company, null, "reports:read", "reports:approve");
        var tokens = await TokensAsync(coded);
        UseManifest(Narrow);
        using (var narrowed = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId))
        {
            await AnswerAsync(narrowed);
        }

        UseFullManifest();
        var again = await TokensAsync(await CodeAsync(session, company, null, "reports:read", "reports:approve"));

        Assert.NotEqual(tokens.GrantId, again.GrantId);
        Assert.Equal(["reports:approve", "reports:read"], (await StoredAsync(again.GrantId)).Order(StringComparer.Ordinal));
        Assert.Equal(["reports:approve", "reports:read"], AccessTokens.Array(again.AccessToken, "permissions").Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task An_empty_result_is_stored_and_still_issues_a_token_with_no_permissions()
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read");
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        await SetRoleInAsync(userId, company, await AddRoleAsync(company, "None", "templates:manage"));

        using var response = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(await StoredAsync(tokens.GrantId));
    }
}
