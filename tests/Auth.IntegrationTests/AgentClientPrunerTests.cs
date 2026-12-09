using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Auth.Server.Sessions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 11 (the pruner) and Storage.</summary>
public sealed class AgentClientPrunerTests : AgentTestBase
{
    public AgentClientPrunerTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        // A personal space holds what the manifest's private block gives it; the grants of this class are also made in one.
        Factory.WithManifest(AuthAppFactory.DefaultManifest + AuthAppFactory.McpBlock() + AuthAppFactory.PrivateBlock);
    }

    [Fact]
    public async Task A_dynamic_client_unused_for_an_hour_is_deleted()
    {
        var client = await RegisterAsync();
        Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(1));

        await RunAgentPrunerAsync();

        Assert.Null(await ClientRowAsync(client));
    }

    [Fact]
    public async Task A_client_named_by_an_authorization_request_within_the_hour_is_kept()
    {
        var client = await RegisterAsync();
        Clock.Advance(TimeSpan.FromMinutes(50));
        await StartAsync(Query(client));
        Clock.Advance(TimeSpan.FromMinutes(20));

        await RunAgentPrunerAsync();

        Assert.NotNull(await ClientRowAsync(client));
    }

    [Fact]
    public async Task A_first_arrival_that_loses_its_client_to_the_pruner_is_invalid_client_and_not_a_500()
    {
        var client = await RegisterAsync();
        var applicationId = (await ClientRowAsync(client))!.ApplicationId;
        // The pruner's step: the client row locked for update, the client deleted a moment later.
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"""SELECT 1 FROM "AgentClients" WHERE "ApplicationId" = {applicationId} FOR UPDATE""", TestContext.Current.CancellationToken);

        var arrival = AuthorizeAsync(Query(client));
        await WaitForLockWaitAsync(arrival);   // the arrival waits on the row; without its share lock it would run on to the insert
        await db.Database.ExecuteSqlAsync($"""DELETE FROM "OpenIddictApplications" WHERE "Id" = {applicationId}""", TestContext.Current.CancellationToken);
        await transaction.CommitAsync(TestContext.Current.CancellationToken);

        using var response = await arrival;
        Assert.Equal(AgentErrors.InvalidClient, AgentFlows.ConsentErrorOf(response));
        Assert.Equal(0, await InDbAsync(d => d.PendingAgentRequests.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_pruner_that_waits_behind_a_first_arrival_keeps_the_client_the_arrival_names()
    {
        var client = await RegisterAsync();
        var applicationId = (await ClientRowAsync(client))!.ApplicationId;
        Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(1));   // unused for an hour: the pruner's list names it
        // The test holds the application row, so the arrival stops at the foreign-key check of its insert, with its share lock on the client row.
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"""SELECT 1 FROM "OpenIddictApplications" WHERE "Id" = {applicationId} FOR UPDATE""", TestContext.Current.CancellationToken);
        var arrival = AuthorizeAsync(Query(client));
        await HeldLock.WaitForWaitersAsync(Factory, 1, arrival);
        var pruner = RunAgentPrunerAsync();   // lists the client, then waits for its row behind the arrival's share lock
        await HeldLock.WaitForWaitersAsync(Factory, 2, arrival);
        await transaction.CommitAsync(TestContext.Current.CancellationToken);

        using var response = await arrival;
        await pruner;

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.NotNull(await ClientRowAsync(client));
        Assert.Equal(1, await InDbAsync(d => d.PendingAgentRequests.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_client_with_a_request_in_flight_is_kept_however_old_its_dates_are()
    {
        var client = await RegisterAsync();
        await StartAsync(Query(client));
        // Only the request can keep it: both dates say it is long unused.
        await InDbAsync(db => db.AgentClients.ExecuteUpdateAsync(s => s.SetProperty(c => c.LastUsedAt, Clock.GetUtcNow().AddDays(-200))
            .SetProperty(c => c.RegisteredAt, Clock.GetUtcNow().AddDays(-200)), TestContext.Current.CancellationToken));

        await RunAgentPrunerAsync();

        Assert.NotNull(await ClientRowAsync(client));
    }

    [Fact]
    public async Task A_metadata_client_fetched_again_within_the_hour_is_kept()
    {
        var doc = FakeMetadataServer.Url();
        Metadata.Serve(doc);
        Assert.Null(await ResolveAsync(doc));
        Clock.Advance(TimeSpan.FromMinutes(61));   // past the copy's hour: the next naming fetches again
        Assert.Null(await ResolveAsync(doc));
        Clock.Advance(TimeSpan.FromMinutes(30));

        await RunAgentPrunerAsync();

        Assert.NotNull(await ClientRowAsync(doc));   // 91 minutes after registration, 30 after the last fetch
    }

    [Fact]
    public async Task A_client_whose_only_grant_was_revoked_13_days_ago_is_kept_and_at_15_days_is_deleted()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        await RevokeAsync(tokens.GrantId);
        // Unused for far longer than 90 days, so only the 14-day rule can keep it.
        await InDbAsync(db => db.AgentClients.ExecuteUpdateAsync(s => s.SetProperty(c => c.LastUsedAt, Clock.GetUtcNow().AddDays(-200))
            .SetProperty(c => c.RegisteredAt, Clock.GetUtcNow().AddDays(-200)), TestContext.Current.CancellationToken));

        Clock.Advance(TimeSpan.FromDays(13));
        await RunAgentPrunerAsync();
        Assert.NotNull(await ClientRowAsync(coded.Started.ClientId));

        Clock.Advance(TimeSpan.FromDays(2));
        await RunAgentPrunerAsync();
        Assert.Null(await ClientRowAsync(coded.Started.ClientId));
    }

    [Fact]
    public async Task A_redeemed_client_whose_grant_rows_are_gone_is_kept_until_90_days_after_its_last_use()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        await RevokeAsync(tokens.GrantId);
        Clock.Advance(TimeSpan.FromDays(15));
        await Factory.Services.GetRequiredService<TokenPruner>().PruneOnceAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));   // the cascade

        await RunAgentPrunerAsync();
        Assert.NotNull(await ClientRowAsync(coded.Started.ClientId));   // redeemed once: the 90-day rule, not the hour

        Clock.Advance(TimeSpan.FromDays(76));   // 91 days after the last use
        await RunAgentPrunerAsync();
        Assert.Null(await ClientRowAsync(coded.Started.ClientId));
    }

    [Fact]
    public async Task Token_pruning_keeps_a_live_grant_30_days_old()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        var refresh = tokens.RefreshToken;
        for (var step = 0; step < 2; step++)
        {
            Clock.Advance(TimeSpan.FromDays(13));
            using var response = await RefreshAsync(refresh, coded.Started.ClientId);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            refresh = (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
                .GetProperty("refresh_token").GetString()!;
        }

        Clock.Advance(TimeSpan.FromDays(4));   // 30 days after consent
        await Factory.Services.GetRequiredService<TokenPruner>().PruneOnceAsync(TestContext.Current.CancellationToken);

        Assert.True(await IsLiveAsync(tokens.GrantId));
        using var after = await RefreshAsync(refresh, coded.Started.ClientId);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
    }

    [Fact]
    public async Task A_grant_idle_for_more_than_14_days_is_not_live_and_the_pruner_records_idle()
    {
        var (company, _, session) = await PersonAsync();
        var tokens = await TokensAsync(await CodeAsync(session, company));
        Clock.Advance(TimeSpan.FromDays(14) + TimeSpan.FromMinutes(1));

        Assert.False(await IsLiveAsync(tokens.GrantId));
        await RunAgentPrunerAsync();
        Assert.Equal(AgentGrant.ReasonIdle, (await InDbAsync(db => db.AgentGrants.AsNoTracking()
            .SingleAsync(g => g.Id == tokens.GrantId, TestContext.Current.CancellationToken))).RevokedReason);
    }

    [Fact]
    public async Task The_pruning_service_is_part_of_the_host_and_runs_every_ten_minutes()
    {
        await using var factory = new AuthAppFactory(Postgres, Keys).WithClock(Clock).WithMcp(true, true);
        _ = factory.Services;
        Assert.Single(factory.Services.GetServices<IHostedService>().OfType<AgentGrantPruningService>());
        Assert.Equal(TimeSpan.FromMinutes(10), AgentGrantPruner.Interval);
    }

    [Fact]
    public async Task A_client_whose_grants_ended_over_14_days_ago_and_unused_for_90_days_is_deleted()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        await RevokeAsync(tokens.GrantId);
        Clock.Advance(TimeSpan.FromDays(91));

        await RunAgentPrunerAsync();

        Assert.Null(await ClientRowAsync(coded.Started.ClientId));
    }

    [Fact]
    public async Task A_client_with_a_live_grant_is_never_deleted()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        await InDbAsync(db => db.AgentClients.ExecuteUpdateAsync(s => s.SetProperty(c => c.LastUsedAt, Clock.GetUtcNow().AddDays(-200))
            .SetProperty(c => c.RegisteredAt, Clock.GetUtcNow().AddDays(-200)), TestContext.Current.CancellationToken));

        await RunAgentPrunerAsync();

        Assert.NotNull(await ClientRowAsync(coded.Started.ClientId));
        Assert.True(await IsLiveAsync(tokens.GrantId));
    }

    [Fact]
    public async Task A_client_with_an_unredeemed_grant_is_kept_and_the_grant_goes_after_a_day()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        Clock.Advance(TimeSpan.FromHours(2));

        await RunAgentPrunerAsync();
        Assert.NotNull(await ClientRowAsync(coded.Started.ClientId));

        Clock.Advance(TimeSpan.FromDays(1));
        await RunAgentPrunerAsync();
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task Operator_and_blocked_clients_are_never_deleted()
    {
        var blocked = await RegisterAsync();
        await InDbAsync(db => db.AgentClients.Where(c => c.ClientId == blocked)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.BlockedAt, Clock.GetUtcNow()), TestContext.Current.CancellationToken));
        var added = await AddOperatorClientAsync("Admitted agent");
        Clock.Advance(TimeSpan.FromDays(200));

        await RunAgentPrunerAsync();

        Assert.NotNull(await ClientRowAsync(blocked));
        Assert.NotNull(await ClientRowAsync(added));
    }

    [Fact]
    public async Task Expired_requests_go_an_hour_after_they_expire()
    {
        await StartAsync();
        Clock.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromMinutes(61));

        await RunAgentPrunerAsync();

        Assert.Equal(0, await InDbAsync(db => db.PendingAgentRequests.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_grant_past_its_end_is_recorded_expired_with_an_audit_row_and_an_ended_one_without()
    {
        var (company, userId, session) = await PersonAsync();
        var expired = await TokensAsync(await CodeAsync(session, company));
        await InDbAsync(db => db.AgentGrants.Where(g => g.Id == expired.GrantId)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.ExpiresAt, Clock.GetUtcNow()), TestContext.Current.CancellationToken));
        var ended = await TokensAsync(await CodeAsync(session, await PersonalSpaceAsync(userId)));
        await InDbAsync(db => db.Database.ExecuteSqlAsync(
            $"""UPDATE "OpenIddictAuthorizations" SET "Status" = 'revoked' WHERE "Id" = (SELECT "AuthorizationId" FROM "AgentGrants" WHERE "Id" = {ended.GrantId})""",
            TestContext.Current.CancellationToken));
        Clock.Advance(TimeSpan.FromSeconds(1));

        await RunAgentPrunerAsync();

        var rows = await InDbAsync(db => db.AgentGrants.AsNoTracking().ToDictionaryAsync(g => g.Id, TestContext.Current.CancellationToken));
        Assert.Equal(AgentGrant.ReasonExpired, rows[expired.GrantId].RevokedReason);
        Assert.Equal(AgentGrant.ReasonEnded, rows[ended.GrantId].RevokedReason);
        Assert.Single(await AuditAsync("agent.grant_revoked"));
    }

    [Fact]
    public async Task A_grant_past_its_end_whose_authorization_was_revoked_elsewhere_is_recorded_ended_not_expired()
    {
        var (company, _, session) = await PersonAsync();
        var tokens = await TokensAsync(await CodeAsync(session, company));
        await InDbAsync(db => db.Database.ExecuteSqlAsync(
            $"""UPDATE "OpenIddictAuthorizations" SET "Status" = 'revoked' WHERE "Id" = (SELECT "AuthorizationId" FROM "AgentGrants" WHERE "Id" = {tokens.GrantId})""",
            TestContext.Current.CancellationToken));
        await InDbAsync(db => db.AgentGrants.Where(g => g.Id == tokens.GrantId)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.ExpiresAt, Clock.GetUtcNow()), TestContext.Current.CancellationToken));
        Clock.Advance(TimeSpan.FromSeconds(1));

        await RunAgentPrunerAsync();

        var row = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(g => g.Id == tokens.GrantId, TestContext.Current.CancellationToken));
        Assert.Equal(AgentGrant.ReasonEnded, row.RevokedReason);
        Assert.Empty(await AuditAsync("agent.grant_revoked"));
    }

    private async Task RevokeAsync(Guid grantId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await scope.ServiceProvider.GetRequiredService<AgentGrantRevoker>()
            .RevokeAsync(grantId, AgentGrant.ReasonPerson, null, audited: true, TestContext.Current.CancellationToken);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await transaction.CommitAsync(TestContext.Current.CancellationToken);
    }
}
