using System.Security.Claims;
using Auth.Infrastructure.Persistence;
using Auth.Server.Audit;
using Auth.Server.Email;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;

namespace Auth.Server.Agents;

public static class AgentGrantDefaults
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(90);
    public static readonly TimeSpan RefreshSlide = TimeSpan.FromDays(14);
    public static readonly TimeSpan UnredeemedLifetime = TimeSpan.FromDays(1);
}

public sealed record ConsentIssue(ClaimsPrincipal? Principal);

/// <summary>
/// Spec 0023 → Authorization endpoint, step 3, Approved: inside the caller's transaction, under the company lock, the person, the client
/// and the membership again; the approved permissions the person still holds; a permanent authorization, its AgentGrants row and the
/// agent.consent_granted row. A principal to sign in, or no principal for the access_denied of a denial.
/// </summary>
public sealed class ConsentIssuer(
    AuthDbContext db, MembershipReader memberships, ManifestHolder manifest, IOpenIddictAuthorizationManager authorizations, AuditLog audit,
    McpFeature feature, TimeProvider clock)
{
    /// <summary>
    /// The lock order of every writer that touches an account and its spaces, taken before any request row is written. Account deletion
    /// locks the person's membership rows, then the account row (which cascades to the request row and to the grants), then deletes the
    /// personal space's row; member removal and company deletion lock the company row, then delete the account. A transaction that held
    /// the request row and then waited for the space or the account would meet one of them half way (a deadlock, a 500 at the browser).
    /// So: a personal space takes the person's membership rows first, then the space's row; an organization takes the company row. Only
    /// then may the request row change. <see langword="false"/> when the space is gone.
    /// </summary>
    public static async Task<bool> LockSpaceAsync(AuthDbContext db, Guid userId, Guid companyId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        var personal = (short)CompanyKind.Personal;
        var isPersonal = await db.Database
            .SqlQuery<int>($"""SELECT 1 AS "Value" FROM "Companies" WHERE "Id" = {companyId} AND "Kind" = {personal}""")
            .ToListAsync(cancellationToken);
        if (isPersonal.Count == 1)
        {
            _ = await db.Database
                .SqlQuery<Guid>($"""SELECT "UserId" AS "Value" FROM "Memberships" WHERE "UserId" = {userId} ORDER BY "UserId", "CompanyId" FOR UPDATE""")
                .ToListAsync(cancellationToken);
        }

        return await CompanyLock.AcquireSpaceAsync(db, companyId, cancellationToken);
    }

    /// <summary>The first lock of the second arrival for an approved request (true: nothing to lock, or the space is there).</summary>
    public Task<bool> LockForIssueAsync(PendingAgentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return request is { Decision: PendingAgentRequest.Approved, UserId: { } userId, CompanyId: { } companyId }
            ? LockSpaceAsync(db, userId, companyId, cancellationToken)
            : Task.FromResult(true);
    }

    public async Task<ConsentIssue> IssueAsync(PendingAgentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request is not { UserId: { } userId, CompanyId: { } companyId, ApprovedPermissions: { } approved })
        {
            return new ConsentIssue(null);
        }

        if (!await CompanyLock.AcquireSpaceAsync(db, companyId, cancellationToken))
        {
            return new ConsentIssue(null);   // the company is gone (Review Focus 4)
        }

        var person = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new { u.Email, u.SecurityStamp }).SingleOrDefaultAsync(cancellationToken);
        var client = await db.AgentClients.AsNoTracking().SingleOrDefaultAsync(c => c.ApplicationId == request.ApplicationId, cancellationToken);
        var tenant = await memberships.ReadInCompanyAsync(userId, companyId, cancellationToken);
        if (person is null || client is null || client.BlockedAt is not null || tenant is null
            || (AgentClientStore.IsSelfRegistered(client) && !feature.Option.SelfRegistration))
        {
            return new ConsentIssue(null);
        }

        // The person left and came back after approving: a different membership (spec step 3, "same JoinedAt"). The approval time is the
        // ticket's expiry less its lifetime, as DecideAsync wrote it.
        if (request.TicketExpiresAt is { } expires && tenant.JoinedAt > expires - ConsentService.TicketLifetime)
        {
            return new ConsentIssue(null);
        }

        var product = AgentScopes.ProductPermissions(manifest.Current);
        var granted = approved.Where(p => tenant.Holds(p) && product.Contains(p, StringComparer.Ordinal)).ToArray();
        if (granted.Length == 0)
        {
            return new ConsentIssue(null);
        }

        var now = StorableTime.Now(clock);
        var descriptor = new OpenIddictAuthorizationDescriptor
        {
            ApplicationId = request.ApplicationId,
            CreationDate = now,
            Status = OpenIddictConstants.Statuses.Valid,
            Subject = userId.ToString(),
            Type = OpenIddictConstants.AuthorizationTypes.Permanent,
        };
        // The set the person approved (spec 0023 A11). A refresh reads it as what a request may name and as the refresh token's scopes;
        // the grant's own permissions narrow over time, this set does not.
        foreach (var name in granted)
        {
            descriptor.Scopes.Add(name);
        }

        var authorization = await authorizations.CreateAsync(descriptor, cancellationToken);
        var authorizationId = await authorizations.GetIdAsync(authorization, cancellationToken)
            ?? throw new InvalidOperationException("The authorization of a grant has no id.");

        var grant = new AgentGrant
        {
            Id = Guid.CreateVersion7(),
            AuthorizationId = authorizationId,
            UserId = userId,
            CompanyId = companyId,
            MembershipJoinedAt = tenant.JoinedAt,
            ApplicationId = request.ApplicationId,
            Resource = request.Resource,
            Permissions = granted,
            SecurityStamp = person.SecurityStamp ?? "",
            CreatedAt = now,
            ExpiresAt = now + AgentGrantDefaults.Lifetime,
            RefreshExpiresAt = now + AgentGrantDefaults.RefreshSlide,
        };
        db.AgentGrants.Add(grant);
        audit.Stage(
            new AuditEntry
            {
                Kind = AuditKinds.AgentConsentGranted,
                SubjectUserId = userId,
                SubjectEmail = person.Email,
                OrgId = companyId,
                OrgName = tenant.CompanyName,
                Details = new Dictionary<string, object?>
                {
                    ["grant_id"] = grant.Id,
                    ["client_id"] = client.ClientId,
                    ["client_name"] = client.Name,
                    ["method"] = client.Method,
                    ["resource"] = request.Resource,
                    ["permissions"] = granted,
                },
            },
            Actor.Of(tenant));
        await db.SaveChangesAsync(cancellationToken);

        return new ConsentIssue(AgentPrincipal.Create(new AgentPrincipalValues(
            userId, companyId, tenant.Kind, granted, client.ClientId, grant.Id, request.Resource, authorizationId)));
    }
}
