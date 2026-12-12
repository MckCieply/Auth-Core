using Auth.Infrastructure.Persistence;
using Auth.Server.Email;
using Auth.Server.Login;
using Auth.Server.Sessions;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.Server.Agents;

public sealed record GrantCheck(AgentGrant? Grant, AgentClient? Client, TenantContext? Tenant, string[] Permissions, string? FinalReason)
{
    public bool Passed => Grant is not null && Client is not null && Tenant is not null;

    public static GrantCheck Failed(string? finalReason = null, AgentGrant? grant = null) => new(grant, null, null, [], finalReason);
}

/// <summary>
/// Spec 0023 → Token endpoint, the grant check (Decision 10), inside the caller's transaction. Locks, in the order of spec 0015 → Lock
/// order: the membership and the account (key share), the client row (FOR UPDATE at a first redemption, FOR SHARE at a refresh), the grant
/// row (FOR UPDATE). The grant is read once without a lock to learn whose locks to take, and again under its lock.
/// </summary>
public sealed class AgentGrantCheck(AuthDbContext db, MembershipReader memberships, ManifestHolder manifest, McpFeature feature, TimeProvider clock)
{
    public async Task<GrantCheck> RunAsync(Guid grantId, string? authorizationId, bool firstRedemption, CancellationToken cancellationToken)
    {
        var seen = await db.AgentGrants.AsNoTracking().SingleOrDefaultAsync(g => g.Id == grantId, cancellationToken);
        if (seen is null || !string.Equals(seen.AuthorizationId, authorizationId, StringComparison.Ordinal))
        {
            return GrantCheck.Failed();
        }

        // 5. and 4. The membership of the grant's company, the same JoinedAt to the microsecond, then the account.
        var space = new SessionSpace(seen.CompanyId, SessionCompany.MicrosOf(seen.MembershipJoinedAt));
        if (!await SpaceLocks.HoldAsync(db, seen.UserId, space, cancellationToken)
            || !await AtomicSignInResult.AccountExistsAsync(db, seen.UserId, cancellationToken))
        {
            return GrantCheck.Failed(AgentGrant.ReasonMembershipEnded, seen);
        }

        // 2. The client.
        var client = await LockClientAsync(seen.ApplicationId, firstRedemption, cancellationToken);
        if (client is null)
        {
            return GrantCheck.Failed();
        }

        if (client.BlockedAt is not null)
        {
            return GrantCheck.Failed(AgentGrant.ReasonClientBlocked, seen);
        }

        // 1. The grant under its lock.
        var grant = await db.AgentGrants
            .FromSql($"""SELECT * FROM "AgentGrants" WHERE "Id" = {grantId} FOR UPDATE""")
            .SingleOrDefaultAsync(cancellationToken);
        var now = StorableTime.Now(clock);
        if (grant is null || grant.RevokedAt is not null || !await AuthorizationValidAsync(grant.AuthorizationId, cancellationToken))
        {
            return GrantCheck.Failed();
        }

        if (grant.ExpiresAt <= now)
        {
            return GrantCheck.Failed(AgentGrant.ReasonExpired, grant);
        }

        if (firstRedemption && grant.FirstUsedAt is not null)
        {
            // The same code again, after waiting for the first redemption's locks: a replay. The grant ends with its tokens
            // (spec 0023 -> Token endpoint: a second redemption revokes the tokens of its authorization).
            return GrantCheck.Failed(AgentGrant.ReasonEnded, grant);
        }

        if (!firstRedemption && (grant.FirstUsedAt is null || grant.RefreshExpiresAt <= now))
        {
            return GrantCheck.Failed();
        }

        // 3. The resource is still configured.
        if (ResourceUris.Match(grant.Resource, feature.Settings.Resources) is null)
        {
            return GrantCheck.Failed();
        }

        // 4. The security stamp recorded at consent.
        var stamp = await db.Users.AsNoTracking().Where(u => u.Id == grant.UserId).Select(u => u.SecurityStamp).SingleAsync(cancellationToken);
        if (!string.Equals(stamp ?? "", grant.SecurityStamp, StringComparison.Ordinal))
        {
            return GrantCheck.Failed();
        }

        // 6. granted, intersected with what the person holds now and with the catalog's product permissions, and written back to the grant (A11).
        // An empty set still issues a token.
        var tenant = await memberships.ReadInCompanyAsync(grant.UserId, grant.CompanyId, cancellationToken);
        if (tenant is null)
        {
            return GrantCheck.Failed(AgentGrant.ReasonMembershipEnded, grant);
        }

        var product = AgentScopes.ProductPermissions(manifest.Current);
        var permissions = grant.Permissions.Where(p => tenant.Holds(p) && product.Contains(p, StringComparer.Ordinal)).ToArray();
        if (permissions.Length != grant.Permissions.Length)
        {
            // Spec 0023 amendment A11: what this token drops is dropped from the grant, under its lock, in the caller's transaction.
            // A permission lost here never comes back to this grant; only a new approval, which is a new grant, gives it again.
            grant.Permissions = permissions;
        }

        return new GrantCheck(grant, client, tenant, permissions, null);
    }

    private async Task<AgentClient?> LockClientAsync(string applicationId, bool forUpdate, CancellationToken cancellationToken) =>
        forUpdate
            ? await db.AgentClients.FromSql($"""SELECT * FROM "AgentClients" WHERE "ApplicationId" = {applicationId} FOR UPDATE""")
                .SingleOrDefaultAsync(cancellationToken)
            : await db.AgentClients.FromSql($"""SELECT * FROM "AgentClients" WHERE "ApplicationId" = {applicationId} FOR SHARE""")
                .SingleOrDefaultAsync(cancellationToken);

    private async Task<bool> AuthorizationValidAsync(string authorizationId, CancellationToken cancellationToken)
    {
        var status = await db.Database
            .SqlQuery<string>($"""SELECT "Status" AS "Value" FROM "OpenIddictAuthorizations" WHERE "Id" = {authorizationId}""")
            .SingleOrDefaultAsync(cancellationToken);
        return status == OpenIddict.Abstractions.OpenIddictConstants.Statuses.Valid;
    }
}
