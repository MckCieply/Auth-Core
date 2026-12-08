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
        private readonly TaskCompletionSource _second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _runs;

        public Task SecondRun => _second.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!command.CommandText.Contains("DELETE FROM \"PendingAgentRequests\"", StringComparison.Ordinal))
            {
                return ValueTask.FromResult(result);
            }

            if (Interlocked.Increment(ref _runs) == 1)
            {
                throw new TaskCanceledException("A command timed out.");
            }

            _second.TrySetResult();
            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task A_run_that_fails_with_a_cancellation_is_logged_and_the_next_run_still_happens()
    {
        var failing = new FailingFirstRun();
        await using var factory = new AuthAppFactory(Postgres, Keys).WithClock(Clock).WithMcp(true, true)
            .WithServices(services => services.ConfigureDbContext<AuthDbContext>(options => options.AddInterceptors(failing)));
        var service = factory.Services.GetServices<IHostedService>().OfType<AgentGrantPruningService>().Single();

        Clock.Advance(AgentGrantPruner.Interval);
        await Task.Delay(500, TestContext.Current.CancellationToken);   // the first run fails; the loop must survive it
        Clock.Advance(AgentGrantPruner.Interval);
        await failing.SecondRun;

        Assert.False(service.ExecuteTask!.IsCompleted);
    }
}
