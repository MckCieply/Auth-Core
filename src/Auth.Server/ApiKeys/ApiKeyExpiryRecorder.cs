using Auth.Infrastructure.Persistence;
using Auth.Server.Audit;
using Auth.Server.Email;
using Microsoft.EntityFrameworkCore;

namespace Auth.Server.ApiKeys;

/// <summary>
/// One pass of the expiry recorder (spec 0020 → Expiry recorder): every key whose expiry has passed, that is not revoked and not yet
/// recorded, gets <c>ExpiryRecordedAt</c> and one <c>api_key.expired</c> row, all in one transaction. Refusal never waits for it: the
/// verification compares <c>ExpiresAt</c> itself.
/// </summary>
public sealed partial class ApiKeyExpiryRecorder(IServiceScopeFactory scopes, TimeProvider clock, ILogger<ApiKeyExpiryRecorder> logger)
{
    public async Task<int> RecordOnceAsync(CancellationToken cancellationToken)
    {
        var now = StorableTime.Now(clock);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<AuditLog>();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // SKIP LOCKED: a key that `revoke-key` holds is left for the next pass, which finds it revoked.
        var due = await db.ApiKeys
            .FromSql($"""
                SELECT * FROM "ApiKeys"
                WHERE "ExpiresAt" <= {now} AND "RevokedAt" IS NULL AND "ExpiryRecordedAt" IS NULL
                ORDER BY "ExpiresAt", "Id"
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);
        foreach (var key in due)
        {
            key.ExpiryRecordedAt = now;
            audit.Stage(new AuditEntry
            {
                Kind = AuditKinds.ApiKeyExpired,
                OrgId = key.CompanyId,
                Details = new Dictionary<string, object?>
                {
                    ["key_id"] = key.Id,
                    ["expires_at"] = ApiKeyFormat.Timestamp(key.ExpiresAt),
                },
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (due.Count > 0)
        {
            LogRecorded(logger, due.Count);
        }

        return due.Count;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Recorded the expiry of {Keys} API keys.")]
    private static partial void LogRecorded(ILogger logger, int keys);
}

/// <summary>Runs <see cref="ApiKeyExpiryRecorder"/> at host start and then every <see cref="Interval"/>. The server's only; the CLI has none.</summary>
public sealed partial class ApiKeyExpiryService(ApiKeyExpiryRecorder recorder, TimeProvider clock, ILogger<ApiKeyExpiryService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, clock);
        try
        {
            do
            {
                await RecordAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping: end the loop normally rather than as a cancelled task, which the host would count as a failure.
        }
    }

    private async Task RecordAsync(CancellationToken stoppingToken)
    {
        try
        {
            await recorder.RecordOnceAsync(stoppingToken);
        }
        catch (Exception) when (stoppingToken.IsCancellationRequested)
        {
            // The host stopped in the middle of a pass: not a failure.
        }
        catch (Exception exception)
        {
            // A failed pass must not take the service down; the next tick tries again, and refusal never depended on it.
            LogFailed(logger, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recording API key expiries failed; it will run again at the next minute.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
