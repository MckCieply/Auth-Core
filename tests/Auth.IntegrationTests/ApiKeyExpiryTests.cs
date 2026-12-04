using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Admin;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → Expiry recorder (criteria 8 and 16).</summary>
public sealed class ApiKeyExpiryTests(PostgresFixture postgres, KeyMaterialFixture keys) : ApiKeyTestBase(postgres, keys)
{
    private ApiKeyExpiryRecorder Recorder => Factory.Services.GetRequiredService<ApiKeyExpiryRecorder>();

    [Fact]
    public async Task An_expired_unrevoked_key_gets_one_row_once()
    {
        var org = await CreateCompanyAsync();
        var expiresAt = Clock.GetUtcNow().AddMinutes(-2);
        var expired = await InsertKeyAsync(org, expiresAt);
        var revokedFirst = await InsertKeyAsync(org, Clock.GetUtcNow().AddMinutes(-3), revokedAt: Clock.GetUtcNow().AddMinutes(-4));
        var revokedAfter = await InsertKeyAsync(org, Clock.GetUtcNow().AddMinutes(-3), revokedAt: Clock.GetUtcNow().AddMinutes(-1));
        var live = await InsertKeyAsync(org, Clock.GetUtcNow().AddMinutes(5));

        Assert.Equal(1, await Recorder.RecordOnceAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, await Recorder.RecordOnceAsync(TestContext.Current.CancellationToken));

        var row = await SingleAsync(AuditKinds.ApiKeyExpired);
        Assert.Equal(org, row.OrgId);
        Assert.Null(row.OrgName);
        Assert.Null(row.ActorUserId);
        Assert.Null(row.ClientIp);
        Assert.Null(row.TargetId);
        Assert.Equal(["expires_at", "key_id"], AuditApi.DetailNames(row));
        Assert.Equal(expired.Id, AuditApi.Text(row, "key_id"));
        Assert.Equal(ApiKeyFormat.Timestamp(expiresAt), AuditApi.Text(row, "expires_at"));
        var recorded = await InDbAsync(db => db.ApiKeys.AsNoTracking()
            .Where(k => k.ExpiryRecordedAt != null).Select(k => k.Id).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal([expired.Id], recorded);
        Assert.DoesNotContain(revokedFirst.Id, recorded);
        Assert.DoesNotContain(revokedAfter.Id, recorded);
        Assert.DoesNotContain(live.Id, recorded);
    }

    [Fact]
    public async Task A_key_expires_when_the_clock_reaches_it_and_is_recorded_by_the_next_pass()
    {
        var org = await CreateCompanyAsync();
        var key = await InsertKeyAsync(org, Clock.GetUtcNow().AddSeconds(30));

        Assert.Equal(0, await Recorder.RecordOnceAsync(TestContext.Current.CancellationToken));
        Clock.Advance(TimeSpan.FromSeconds(30));
        using var refused = await VerifyKeyAsync(key.Key);   // refused at once, before the recorder ran (criterion 16)
        Assert.Equal("{\"active\":false}", await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Empty(await AuditAsync(AuditKinds.ApiKeyExpired));

        Assert.Equal(1, await Recorder.RecordOnceAsync(TestContext.Current.CancellationToken));
        Assert.Equal(key.Id, AuditApi.Text(await SingleAsync(AuditKinds.ApiKeyExpired), "key_id"));
    }

    [Fact]
    public async Task A_key_revoked_by_the_command_after_it_expired_but_before_a_pass_gets_no_row()
    {
        var org = await CreateCompanyAsync();
        var key = await InsertKeyAsync(org, Clock.GetUtcNow().AddMinutes(-1));

        Assert.Equal(AdminCli.Done, (await OperatorCli.RunAsync(Factory, "revoke-key", "--key", key.Id)).Exit);
        Assert.Equal(0, await Recorder.RecordOnceAsync(TestContext.Current.CancellationToken));

        Assert.Empty(await AuditAsync(AuditKinds.ApiKeyExpired));
    }

    [Fact]
    public async Task The_service_runs_a_pass_each_minute_and_a_failed_pass_logs_one_warning_and_retries()
    {
        var org = await CreateCompanyAsync();
        var logs = new CapturingLoggerProvider();
        using var loggers = new LoggerFactory([logs]);
        var failing = new FailingScopes(Factory.Services.GetRequiredService<IServiceScopeFactory>());
        var recorder = new ApiKeyExpiryRecorder(failing, Clock, loggers.CreateLogger<ApiKeyExpiryRecorder>());
        using var service = new ApiKeyExpiryService(recorder, Clock, loggers.CreateLogger<ApiKeyExpiryService>());
        await InsertKeyAsync(org, Clock.GetUtcNow().AddMinutes(-1));

        failing.Fail = true;
        await service.StartAsync(TestContext.Current.CancellationToken);   // the pass at start fails
        await WaitForAsync(() => logs.Entries.Count(e => e.Level == LogLevel.Warning) == 1);
        Assert.Empty(await AuditAsync(AuditKinds.ApiKeyExpired));

        failing.Fail = false;
        Clock.Advance(ApiKeyExpiryService.Interval);   // the next tick succeeds
        await WaitForAsync(async () => (await AuditAsync(AuditKinds.ApiKeyExpired)).Count == 1);
        await service.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, logs.Entries.Count(e => e.Level == LogLevel.Warning));
        Assert.Equal(TimeSpan.FromMinutes(1), ApiKeyExpiryService.Interval);
    }

    private static Task WaitForAsync(Func<bool> condition) => WaitForAsync(() => Task.FromResult(condition()));

    private static async Task WaitForAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition was not met within 10 seconds.");
            await Task.Delay(25, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Scopes of the host, or a failure when <see cref="Fail"/> is set: a pass that cannot reach the database.</summary>
    private sealed class FailingScopes(IServiceScopeFactory inner) : IServiceScopeFactory
    {
        private int _fail;

        public bool Fail
        {
            get => Volatile.Read(ref _fail) == 1;
            set => Volatile.Write(ref _fail, value ? 1 : 0);
        }

        public IServiceScope CreateScope() => Fail ? throw new InvalidOperationException("no database") : inner.CreateScope();
    }
}
