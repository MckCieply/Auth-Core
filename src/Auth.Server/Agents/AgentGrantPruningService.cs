using Microsoft.Extensions.Hosting;

namespace Auth.Server.Agents;

public sealed partial class AgentGrantPruningService(
    IServiceScopeFactory scopes, McpFeature feature, TimeProvider clock, ILogger<AgentGrantPruningService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(AgentGrantPruner.Interval, clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                if (!feature.Enabled)
                {
                    continue;
                }

                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var counts = await scope.ServiceProvider.GetRequiredService<AgentGrantPruner>().RunAsync(stoppingToken);
                    LogPruned(logger, counts.Requests, counts.Unredeemed, counts.Ended, counts.Clients);
                }
                catch (Exception) when (stoppingToken.IsCancellationRequested)
                {
                    // The host stopped in the middle of a run: not a failure.
                }
                catch (Exception exception)
                {
                    // Housekeeping must never take the host down, whatever the exception (a timeout surfaces as a cancellation too).
                    LogFailed(logger, exception.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping: end the loop normally rather than as a cancelled task, which the host would count as a failure.
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Agent pruning: {Requests} requests, {Unredeemed} unredeemed grants, {Ended} ended grants, {Clients} clients.")]
    private static partial void LogPruned(ILogger logger, int requests, int unredeemed, int ended, int clients);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Agent pruning failed ({Reason}); the next run tries again.")]
    private static partial void LogFailed(ILogger logger, string reason);
}
