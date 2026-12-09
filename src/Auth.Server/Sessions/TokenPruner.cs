using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;

namespace Auth.Server.Sessions;

/// <summary>
/// One pruning pass over the OpenIddict store: entries older than the sliding window that are no longer usable
/// (expired, consumed, revoked). Younger entries stay, consumed ones included — reuse detection needs them.
/// </summary>
public sealed partial class TokenPruner(IServiceScopeFactory scopes, TimeProvider clock, ILogger<TokenPruner> logger)
{
    public async Task<(long Tokens, long Authorizations)> PruneOnceAsync(CancellationToken cancellationToken)
    {
        var threshold = clock.GetUtcNow() - SessionPolicy.SlidingLifetime;

        await using var scope = scopes.CreateAsyncScope();
        var tokens = await scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>().PruneAsync(threshold, cancellationToken);
        // Spec 0023 → Lock order: an agent's ended authorization is removed here, under its grant row (locked first, in Id order), because
        // the library's own delete of an authorization cascades to the grant without locking it. The library pass below takes the rest.
        var agents = await PruneAgentAuthorizationsAsync(scope.ServiceProvider.GetRequiredService<AuthDbContext>(), threshold, cancellationToken);
        // Tokens first: an authorization is only removable once no token refers to it.
        var authorizations = await scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>().PruneAsync(threshold, cancellationToken);

        LogPruned(logger, tokens, authorizations + agents);
        return (tokens, authorizations + agents);
    }

    private static async Task<long> PruneAgentAuthorizationsAsync(AuthDbContext db, DateTimeOffset threshold, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database
            .SqlQuery<Guid>($"""
                SELECT g."Id" AS "Value" FROM "AgentGrants" g JOIN "OpenIddictAuthorizations" a ON a."Id" = g."AuthorizationId"
                WHERE a."Status" <> 'valid' AND a."CreationDate" < {threshold}
                  AND NOT EXISTS (SELECT 1 FROM "OpenIddictTokens" t WHERE t."AuthorizationId" = a."Id")
                ORDER BY g."Id" FOR UPDATE OF g
                """)
            .ToListAsync(cancellationToken);
        var removed = await db.Database.ExecuteSqlAsync($"""
            DELETE FROM "OpenIddictAuthorizations" a
            WHERE a."Status" <> 'valid' AND a."CreationDate" < {threshold}
              AND EXISTS (SELECT 1 FROM "AgentGrants" g WHERE g."AuthorizationId" = a."Id")
              AND NOT EXISTS (SELECT 1 FROM "OpenIddictTokens" t WHERE t."AuthorizationId" = a."Id")
            """, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return removed;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Pruned {Tokens} token and {Authorizations} authorization entries.")]
    private static partial void LogPruned(ILogger logger, long tokens, long authorizations);
}
