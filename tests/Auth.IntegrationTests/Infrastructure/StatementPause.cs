using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>
/// Holds the first statement that contains <paramref name="fragment"/> after <see cref="Arm"/> until <see cref="Release"/>, then disarms
/// itself. The held request keeps its transaction and its locks open while it waits. Both waits give up after ten seconds, so a test that
/// never reaches the statement, or never releases it, fails instead of hanging.
/// </summary>
internal sealed class StatementPause(string fragment) : DbCommandInterceptor
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _armed;

    /// <summary>Completes when a request is held at the statement.</summary>
    public Task Reached => _reached.Task.WaitAsync(Patience, TestContext.Current.CancellationToken);

    public void Arm() => Volatile.Write(ref _armed, 1);

    public void Release() => _released.TrySetResult();

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await HoldAsync(command, cancellationToken);
        return result;
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        await HoldAsync(command, cancellationToken);
        return result;
    }

    private async Task HoldAsync(DbCommand command, CancellationToken cancellationToken)
    {
        if (command.CommandText.Contains(fragment, StringComparison.Ordinal) && Interlocked.CompareExchange(ref _armed, 0, 1) == 1)
        {
            _reached.TrySetResult();
            await _released.Task.WaitAsync(Patience, cancellationToken);
        }
    }
}
