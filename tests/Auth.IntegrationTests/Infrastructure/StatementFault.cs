using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>Throws on the first statement that contains <paramref name="fragment"/> while armed, then disarms itself.</summary>
internal sealed class StatementFault(string fragment) : DbCommandInterceptor
{
    public bool Armed { get; set; }

    public bool Fired { get; private set; }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Fail(command);
        return ValueTask.FromResult(result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Fail(command);
        return ValueTask.FromResult(result);
    }

    private void Fail(DbCommand command)
    {
        if (Armed && command.CommandText.Contains(fragment, StringComparison.Ordinal))
        {
            Armed = false;
            Fired = true;
            throw new InvalidOperationException("injected failure, for the test");
        }
    }
}
