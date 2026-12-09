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
        // Spec 0023 → Lock order: the library's delete of an authorization cascades to its agent grant. So the grants of exactly the
        // authorizations the library's pass will delete are locked first, in Id order, and the pass runs in the same transaction, under those
        // locks. The lock statement repeats the predicate of the OpenIddict 7.7.1 EF store's PruneAsync (older than the threshold, status not
        // valid or ad hoc, and no token left) with the same threshold; a valid grant is never in it, so the token requests of live agents
        // never wait for a pass. During a pass, only the grants of ended authorizations are held, and a backlog is pruned in one
        // transaction (up to a million authorizations; a failure rolls the pass back to the next hour). Tokens were pruned above, holding no
        // grant lock.
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        long authorizations;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            _ = await db.Database
                .SqlQuery<Guid>($"""
                    SELECT g."Id" AS "Value" FROM "AgentGrants" g JOIN "OpenIddictAuthorizations" a ON a."Id" = g."AuthorizationId"
                    WHERE a."CreationDate" < {threshold} AND (a."Status" <> 'valid' OR a."Status" IS NULL OR a."Type" = 'ad-hoc')
                      AND NOT EXISTS (SELECT 1 FROM "OpenIddictTokens" t WHERE t."AuthorizationId" = a."Id")
                    ORDER BY g."Id" FOR UPDATE OF g
                    """)
                .ToListAsync(cancellationToken);
            authorizations = await scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>().PruneAsync(threshold, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        LogPruned(logger, tokens, authorizations);
        return (tokens, authorizations);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Pruned {Tokens} token and {Authorizations} authorization entries.")]
    private static partial void LogPruned(ILogger logger, long tokens, long authorizations);
}
