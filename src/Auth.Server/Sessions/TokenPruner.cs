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
        // old enough to be pruned are locked first, in Id order (the live ones too: a password reset can end an authorization without a
        // grant lock), and the library's authorization pass runs in the same transaction, under those locks. Tokens were pruned above,
        // holding no grant lock.
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        long authorizations;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            _ = await db.Database
                .SqlQuery<Guid>($"""
                    SELECT g."Id" AS "Value" FROM "AgentGrants" g JOIN "OpenIddictAuthorizations" a ON a."Id" = g."AuthorizationId"
                    WHERE a."CreationDate" < {threshold}
                    ORDER BY g."Id" FOR UPDATE OF g
                    """)
                .ToListAsync(cancellationToken);
            // Tokens first: an authorization is only removable once no token refers to it.
            authorizations = await scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>().PruneAsync(threshold, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        LogPruned(logger, tokens, authorizations);
        return (tokens, authorizations);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Pruned {Tokens} token and {Authorizations} authorization entries.")]
    private static partial void LogPruned(ILogger logger, long tokens, long authorizations);
}
