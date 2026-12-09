using System.Data.Common;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023 → Storage: housekeeping never takes the host down.</summary>
public sealed class AgentGrantPruningServiceTests(PostgresFixture postgres, KeyMaterialFixture keys) : AuditTestBase(postgres, keys)
{
    /// <summary>Fails the first run of the pruner with a cancellation nobody asked for, as a timed-out command surfaces, and counts the runs.</summary>
    private sealed class FailingFirstRun : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _runs;

        public Task FirstRun => _first.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        public Task SecondRunTask => _second.Task;

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!command.CommandText.Contains("DELETE FROM \"PendingAgentRequests\"", StringComparison.Ordinal))
            {
                return ValueTask.FromResult(result);
            }

            if (Interlocked.Increment(ref _runs) == 1)
            {
                _first.TrySetResult();
                throw new TaskCanceledException("A command timed out.");
            }

            _second.TrySetResult();
            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Counts the pruner's first statement, so a host that must not prune can be seen not to.</summary>
    private sealed class CountingRuns : DbCommandInterceptor
    {
        private int _runs;

        public int Runs => Volatile.Read(ref _runs);

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("DELETE FROM \"PendingAgentRequests\"", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _runs);
            }

            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task With_the_feature_off_the_service_stays_up_and_prunes_nothing()
    {
        // A negative claim has no signal to wait for, so the clock advances repeatedly over a bounded window and the count must stay zero.
        var counting = new CountingRuns();
        await using var factory = new AuthAppFactory(Postgres, Keys).WithClock(Clock)
            .WithServices(services => services.ConfigureDbContext<AuthDbContext>(options => options.AddInterceptors(counting)));
        var service = factory.Services.GetServices<IHostedService>().OfType<AgentGrantPruningService>().Single();

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(2);
        while (DateTime.UtcNow < deadline)
        {
            Clock.Advance(AgentGrantPruner.Interval);
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.Equal(0, counting.Runs);
        Assert.False(service.ExecuteTask!.IsCompleted);
    }

    [Fact]
    public async Task A_run_that_fails_with_a_cancellation_is_logged_and_the_next_run_still_happens()
    {
        var failing = new FailingFirstRun();
        await using var factory = new AuthAppFactory(Postgres, Keys).WithClock(Clock).WithMcp(true, true)
            .WithServices(services => services.ConfigureDbContext<AuthDbContext>(options => options.AddInterceptors(failing)));
        var service = factory.Services.GetServices<IHostedService>().OfType<AgentGrantPruningService>().Single();

        Clock.Advance(AgentGrantPruner.Interval);
        await failing.FirstRun;
        // The race: the loop arms its next timer on the fake clock only after it has logged the failed run, and an advance that lands before
        // that arming is lost. So the clock advances again until the second run shows (bounded by the deadline), instead of one advance
        // after a fixed wait.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!failing.SecondRunTask.IsCompleted && DateTime.UtcNow < deadline)
        {
            Clock.Advance(AgentGrantPruner.Interval);
            await Task.WhenAny(failing.SecondRunTask, Task.Delay(50, TestContext.Current.CancellationToken));
        }

        Assert.True(failing.SecondRunTask.IsCompleted, "the loop did not run again after a failed run");

        Assert.False(service.ExecuteTask!.IsCompleted);
    }
}
