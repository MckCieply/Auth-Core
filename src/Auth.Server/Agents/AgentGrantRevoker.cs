using Auth.Infrastructure.Persistence;
using Auth.Server.Audit;
using Auth.Server.Email;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Revocation: RevokedAt and the reason by one conditional update, the authorization and every token of it, and
/// agent.grant_revoked. The caller owns the transaction, saves and commits.
/// <para>
/// The canonical lock order of every path that revokes or deletes agent grants, tokens or authorizations, cascades included (ruling
/// final-lock-order): first the parent rows in spec 0015's order (the company, then the address, then the membership rows, then the account row; then the
/// client row where a path has one),
/// then the affected agent grant rows, <c>FOR UPDATE ORDER BY "Id"</c>, then the tokens, then the authorizations. A path that deletes
/// a row whose delete cascades to a grant locks that grant first. A deadlock aborts one transaction (40P01); this order avoids it.
/// The one exception is company deletion: it locks its grant set (the company's and the doomed members') before the doomed members' account
/// rows, because <c>AccountDeletion</c> must delete the mail rows before it locks any account row. It is safe while every path that holds a
/// doomed member's account row and then waits for a grant reached that account through the member's membership in this company (a doomed
/// member has no other), which the deletion has already deleted. The deletion locks no other account.
/// </para>
/// </summary>
public sealed class AgentGrantRevoker(
    AuthDbContext db, IOpenIddictAuthorizationManager authorizations, IOpenIddictTokenManager tokens, AuditLog audit, TimeProvider clock)
{
    public async Task<bool> RevokeAsync(Guid grantId, string reason, Guid? actorUserId, bool audited, CancellationToken cancellationToken)
    {
        var now = StorableTime.Now(clock);
        var changed = await db.AgentGrants
            .Where(g => g.Id == grantId && g.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.RevokedAt, now).SetProperty(g => g.RevokedReason, reason), cancellationToken);
        if (changed == 0)
        {
            return false;
        }

        var grant = await db.AgentGrants.AsNoTracking()
            .Where(g => g.Id == grantId)
            .Select(g => new
            {
                g.AuthorizationId, g.UserId, g.CompanyId,
                ClientId = db.AgentClients.Where(c => c.ApplicationId == g.ApplicationId).Select(c => c.ClientId).FirstOrDefault(),
                OrgName = db.Companies.Where(c => c.Id == g.CompanyId).Select(c => c.Name).FirstOrDefault(),
            })
            .SingleAsync(cancellationToken);
        // Lock order, as every other path: the tokens first, then the authorization (a reset or a password change goes the same way).
        await tokens.RevokeByAuthorizationIdAsync(grant.AuthorizationId, cancellationToken);
        if (await authorizations.FindByIdAsync(grant.AuthorizationId, cancellationToken) is { } authorization)
        {
            await authorizations.TryRevokeAsync(authorization, cancellationToken);
        }
        if (audited)
        {
            audit.Stage(new AuditEntry
            {
                Kind = AuditKinds.AgentGrantRevoked,
                ActorUserId = actorUserId,
                SubjectUserId = grant.UserId,
                OrgId = grant.CompanyId,
                OrgName = grant.OrgName,
                Details = new Dictionary<string, object?> { ["grant_id"] = grantId, ["client_id"] = grant.ClientId, ["reason"] = reason },
            });
        }

        return true;
    }

    /// <summary>Spec 0023 → Revocation: the grants of one member (or all, userId null) in a company, inside the removal's transaction.</summary>
    public async Task<int> RevokeInCompanyAsync(Guid companyId, Guid? userId, Guid? actorUserId, CancellationToken cancellationToken)
    {
        // Every grant of the scope is locked first, in Id order, the revoked ones too: the company's delete cascades to them afterwards.
        var scoped = await db.Database
            .SqlQuery<Guid>($"""SELECT "Id" AS "Value" FROM "AgentGrants" WHERE "CompanyId" = {companyId} AND ({userId}::uuid IS NULL OR "UserId" = {userId}) ORDER BY "Id" FOR UPDATE""")
            .ToListAsync(cancellationToken);
        var ids = await db.AgentGrants.AsNoTracking()
            .Where(g => scoped.Contains(g.Id) && g.RevokedAt == null)
            .OrderBy(g => g.Id)
            .Select(g => g.Id)
            .ToListAsync(cancellationToken);
        var revoked = 0;
        foreach (var id in ids)
        {
            revoked += await RevokeAsync(id, AgentGrant.ReasonMembershipEnded, actorUserId, audited: true, cancellationToken) ? 1 : 0;
        }

        return revoked;
    }

    /// <summary>
    /// Decision 22: every other row of the same person, company, client and resource that the partial unique index covers (RevokedAt null,
    /// FirstUsedAt set), live or not, is revoked with replaced before <paramref name="grant"/>'s FirstUsedAt is set.
    /// </summary>
    public async Task ReplaceOlderAsync(AgentGrant grant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(grant);

        var older = await db.AgentGrants.AsNoTracking()
            .Where(g => g.Id != grant.Id && g.UserId == grant.UserId && g.CompanyId == grant.CompanyId
                && g.ApplicationId == grant.ApplicationId && g.Resource == grant.Resource && g.RevokedAt == null && g.FirstUsedAt != null)
            .OrderBy(g => g.Id)
            .Select(g => g.Id)
            .ToListAsync(cancellationToken);
        foreach (var id in older)
        {
            await RevokeAsync(id, AgentGrant.ReasonReplaced, grant.UserId, audited: true, cancellationToken);
        }
    }
}
