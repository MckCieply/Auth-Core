using System.Linq.Expressions;
using Auth.Infrastructure.Persistence;
using Auth.Server.Email;
using Microsoft.EntityFrameworkCore;
using OpenIddict.EntityFrameworkCore.Models;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Auth.Server.Agents;

public sealed record AgentPruneCounts(int Requests, int Unredeemed, int Ended, int Clients);

/// <summary>Spec 0023 → Storage: requests, unredeemed grants, ended grants, unused clients. One transaction per part.</summary>
public sealed class AgentGrantPruner(AuthDbContext db, AgentGrantRevoker revoker, TimeProvider clock)
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    public async Task<AgentPruneCounts> RunAsync(CancellationToken cancellationToken)
    {
        var now = StorableTime.Now(clock);
        var requests = await db.PendingAgentRequests.Where(r => r.ExpiresAt < now.AddHours(-1)).ExecuteDeleteAsync(cancellationToken);
        // An unredeemed grant goes with its authorization and the code's token entry; the grant row cascades from the authorization.
        var unredeemedBefore = now - AgentGrantDefaults.UnredeemedLifetime;
        int unredeemed;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            // Spec 0023 → Lock order: the revoker takes the grant row, then the tokens, then the authorization. The stale grants are locked
            // first, in Id order, and the deletes follow (the authorization's delete cascades to the grant, which is already held).
            await db.Database
                .SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM "AgentGrants" WHERE "FirstUsedAt" IS NULL AND "CreatedAt" < {unredeemedBefore} ORDER BY "Id" FOR UPDATE""")
                .ToListAsync(cancellationToken);
            await db.Database.ExecuteSqlAsync(
                $"""DELETE FROM "OpenIddictTokens" WHERE "AuthorizationId" IN (SELECT "AuthorizationId" FROM "AgentGrants" WHERE "FirstUsedAt" IS NULL AND "CreatedAt" < {unredeemedBefore})""",
                cancellationToken);
            unredeemed = await db.Database.ExecuteSqlAsync(
                $"""DELETE FROM "OpenIddictAuthorizations" WHERE "Id" IN (SELECT "AuthorizationId" FROM "AgentGrants" WHERE "FirstUsedAt" IS NULL AND "CreatedAt" < {unredeemedBefore})""",
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        var ended = 0;
        var candidates = await db.AgentGrants.AsNoTracking()
            .Where(g => g.FirstUsedAt != null && g.RevokedAt == null
                && (g.ExpiresAt <= now || g.RefreshExpiresAt <= now
                    || !db.Set<OpenIddictEntityFrameworkCoreAuthorization>().Any(a => a.Id == g.AuthorizationId && a.Status == Statuses.Valid)))
            .Select(g => new
            {
                g.Id,
                g.ExpiresAt,
                g.RefreshExpiresAt,
                AuthorizationEnded = !db.Set<OpenIddictEntityFrameworkCoreAuthorization>().Any(a => a.Id == g.AuthorizationId && a.Status == Statuses.Valid),
            })
            .ToListAsync(cancellationToken);
        foreach (var grant in candidates)
        {
            // The conditional update inside the revoker (RevokedAt is null) makes a grant that another path ended since the list a no-op,
            // so it gets no second audit row.
            // An authorization that is no longer valid means the grant was ended elsewhere (a replay, a revoke) whatever its dates say:
            // it is recorded as ended, not as a lapse it did not die of.
            var (reason, audited) = grant.AuthorizationEnded ? (AgentGrant.ReasonEnded, false)
                : grant.ExpiresAt <= now ? (AgentGrant.ReasonExpired, true)
                : grant.RefreshExpiresAt <= now ? (AgentGrant.ReasonIdle, true)
                : (AgentGrant.ReasonEnded, false);
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (await revoker.RevokeAsync(grant.Id, reason, null, audited, cancellationToken))
            {
                await db.SaveChangesAsync(cancellationToken);
                ended++;
            }

            await transaction.CommitAsync(cancellationToken);
        }

        var prunable = Prunable(now);
        var clients = await db.AgentClients.Where(prunable).Select(c => c.ApplicationId).ToListAsync(cancellationToken);
        var deleted = 0;
        foreach (var applicationId in clients)
        {
            // Spec 0023 → Lock order: the client row first. Every path that uses a client again writes or locks this row (the first
            // arrival's FOR SHARE around its insert, the token endpoint's FOR SHARE or FOR UPDATE), so after the lock the rule is decided again on what
            // is committed now; a client named, approved or redeemed since the list above is kept.
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var locked = await db.Database
                .SqlQuery<string>($"""SELECT "ApplicationId" AS "Value" FROM "AgentClients" WHERE "ApplicationId" = {applicationId} FOR UPDATE""")
                .ToListAsync(cancellationToken);
            if (locked.Count == 0
                || !await db.AgentClients.Where(c => c.ApplicationId == applicationId).Where(prunable).AnyAsync(cancellationToken))
            {
                continue;   // disposing the transaction rolls it back and releases the lock
            }

            // Spec 0023 → Lock order: the client's grant rows, in Id order, before the tokens and authorizations below.
            await db.Database
                .SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM "AgentGrants" WHERE "ApplicationId" = {applicationId} ORDER BY "Id" FOR UPDATE""")
                .ToListAsync(cancellationToken);

            // M8: the client's ended grants, their authorizations and tokens go first, in the same transaction, so the restrict key on
            // AgentGrants.ApplicationId never fires. OpenIddict's own foreign keys do not cascade in the database (see the model
            // snapshot), so the order is tokens, authorizations (the grant rows cascade from them, Task 3), grants, then the application.
            await db.Database.ExecuteSqlAsync($"""DELETE FROM "OpenIddictTokens" WHERE "ApplicationId" = {applicationId}""", cancellationToken);
            await db.Database.ExecuteSqlAsync(
                $"""DELETE FROM "OpenIddictAuthorizations" WHERE "ApplicationId" = {applicationId}""", cancellationToken);
            await db.AgentGrants.Where(g => g.ApplicationId == applicationId).ExecuteDeleteAsync(cancellationToken);
            await db.Database.ExecuteSqlAsync(
                $"""DELETE FROM "OpenIddictApplications" WHERE "Id" = {applicationId}""", cancellationToken);   // AgentClients and pending requests cascade
            await transaction.CommitAsync(cancellationToken);
            deleted++;
        }

        return new AgentPruneCounts(requests, unredeemed, ended, deleted);
    }

    /// <summary>Spec 0023 → Storage: the clients the pruner deletes. Used for the list and again under each client's row lock.</summary>
    private Expression<Func<AgentClient, bool>> Prunable(DateTimeOffset now)
    {
        var hourAgo = now.AddHours(-1);
        var keepSince = now - TimeSpan.FromDays(14);
        var unusedSince = now - TimeSpan.FromDays(90);
        return c => c.BlockedAt == null && c.Method != AgentClient.Operator
            // never a client with a grant that is live, unredeemed, or revoked less than 14 days ago
            && !db.AgentGrants.Any(g => g.ApplicationId == c.ApplicationId && (g.RevokedAt == null || g.RevokedAt > keepSince))
            // never a client that a request names: the run deleted only the requests that expired more than an hour ago, so this keeps a
            // client for a request that is live or ended up to an hour ago
            && !db.PendingAgentRequests.Any(r => r.ApplicationId == c.ApplicationId)
            && (c.RegisteredFrom != null
                // never redeemed (RegisteredFrom goes null at the first redemption, Task 15): an hour after the latest of registration
                // or last fetch (RegisteredAt) and the last request that named it (LastUsedAt)
                ? c.RegisteredAt < hourAgo && (c.LastUsedAt == null || c.LastUsedAt < hourAgo)
                // redeemed once: every grant ended more than 14 days ago, or its rows are gone (TokenPruner's cascade), and unused for 90 days
                : c.LastUsedAt == null || c.LastUsedAt < unusedSince);
    }
}
