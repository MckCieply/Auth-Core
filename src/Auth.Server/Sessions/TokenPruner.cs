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
        // Spec 0023 → Lock order: the library's delete of an authorization cascades to its agent grant. So the grants of every authorization
        // the library's pass could delete are locked first, in Id order, and the pass runs in the same transaction, under those locks. The
        // lock statement is a superset of the OpenIddict 7.7.1 EF store's PruneAsync predicate: older than the same threshold and no token
        // left, with no status term, because a password reset can end a tokenless authorization (a status flip) between this lock and the
        // library's delete. A grant a token request can use has a token, so it is never locked and an agent's token request never waits for its own
        // grant, except a refresh whose token expires during the request (it is refused anyway); a first redemption that replaces an older grant of the same agent that has no token left and is not yet revoked (ReplaceOlderAsync) can wait for one pass. A
        // backlog is pruned in one transaction, and a failure rolls the pass back to the next hour. Tokens were pruned above, holding no
        // grant lock.
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        long authorizations;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            _ = await db.Database
                .SqlQuery<Guid>($"""
                    SELECT g."Id" AS "Value" FROM "AgentGrants" g JOIN "OpenIddictAuthorizations" a ON a."Id" = g."AuthorizationId"
                    WHERE a."CreationDate" < {threshold}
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
