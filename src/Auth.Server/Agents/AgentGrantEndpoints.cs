using System.Linq.Expressions;
using System.Text.Json.Serialization;
using Auth.Infrastructure.Persistence;
using Auth.Server.Api;
using Auth.Server.Email;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;
using OpenIddict.EntityFrameworkCore.Models;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Auth.Server.Agents;

public sealed record AgentGrantClient(string Id, string Name, string Method, string? VerifiedHost);

public sealed record AgentGrantMember(Guid UserId, string Email);

public sealed record AgentGrantView(
    Guid Id, AgentGrantClient Client, Guid OrgId, string OrgName, string Resource, IReadOnlyList<string> Permissions, DateTimeOffset CreatedAt,
    DateTimeOffset? LastUsedAt, DateTimeOffset ExpiresAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AgentGrantMember? Member);

public sealed record AgentGrantList(IReadOnlyList<AgentGrantView> Agents);

public static class AgentGrants
{
    /// <summary>Spec 0023 → Connected agents: redeemed, not revoked, before ExpiresAt and RefreshExpiresAt, authorization valid.</summary>
    public static IQueryable<AgentGrant> Live(IQueryable<AgentGrant> grants, AuthDbContext db, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(grants);
        ArgumentNullException.ThrowIfNull(db);
        return grants.Where(g => g.FirstUsedAt != null && g.RevokedAt == null && g.ExpiresAt > now && g.RefreshExpiresAt > now
            && db.Set<OpenIddictEntityFrameworkCoreAuthorization>().Any(a => a.Id == g.AuthorizationId && a.Status == Statuses.Valid));
    }
}

/// <summary>Spec 0023 → Connected agents. Person tokens only (the API's audience); the org pair guarded like the members list.</summary>
public static class AgentGrantEndpoints
{
    private const string Feature = " Exists only when the manifest turns AI agents on (mcp.enabled).";

    public static IEndpointRouteBuilder MapAgentGrants(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var account = app.MapGroup(McpPaths.AccountAgents).RequireAuthorization().WithTags("Agents");
        account.MapGet("", ListMineAsync)
            .WithDescription("Lists the AI agents connected to the signed-in person, newest first." + Feature).Produces<AgentGrantList>().ProducesGuarded();
        account.MapDelete("{id:guid}", RevokeMineAsync)
            .WithDescription("Revokes one of the signed-in person's agent connections." + Feature).Produces(StatusCodes.Status204NoContent)
            .ProducesError(StatusCodes.Status404NotFound, TenancyErrors.NotFound).ProducesGuarded();

        var org = app.MapGroup(McpPaths.OrgAgents).RequireAuthorization().WithTags("Agents");
        org.MapGet("", ListOrgAsync)
            .WithDescription("Lists the AI agents connected for the company, for a member who holds the members.manage permission." + Feature).Produces<AgentGrantList>()
            .ProducesError(StatusCodes.Status403Forbidden, TenancyErrors.Forbidden).ProducesGuarded();
        org.MapDelete("{id:guid}", RevokeOrgAsync)
            .WithDescription("Revokes one agent connection of the company." + Feature).Produces(StatusCodes.Status204NoContent)
            .ProducesError(StatusCodes.Status403Forbidden, TenancyErrors.Forbidden)
            .ProducesError(StatusCodes.Status404NotFound, TenancyErrors.NotFound).ProducesGuarded();
        return app;
    }

    public static async Task<IResult> ListMineAsync(HttpContext http, AuthDbContext db, ManifestHolder manifest, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (!Guid.TryParse(http.User.FindFirst(Claims.Subject)?.Value, out var userId))
        {
            return ApiResults.Error(TenancyErrors.SessionRequired);
        }

        return ApiResults.Ok(new AgentGrantList(await ViewsAsync(db, manifest, clock, g => g.UserId == userId, withMember: false, http.RequestAborted)));
    }

    public static async Task<IResult> ListOrgAsync(HttpContext http, AuthDbContext db, MembershipReader memberships, ManifestHolder manifest, TimeProvider clock)
    {
        var access = await CompanyAccess.AuthorizeAsync(http, memberships, [PermissionCatalog.MembersManage]);
        if (access.Failure is { } failure)
        {
            return failure;
        }

        var companyId = access.Caller!.CompanyId;
        return ApiResults.Ok(new AgentGrantList(await ViewsAsync(db, manifest, clock, g => g.CompanyId == companyId, withMember: true, http.RequestAborted)));
    }

    public static async Task<IResult> RevokeMineAsync(Guid id, HttpContext http, AuthDbContext db, AgentGrantRevoker revoker, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (!Guid.TryParse(http.User.FindFirst(Claims.Subject)?.Value, out var userId))
        {
            return ApiResults.Error(TenancyErrors.SessionRequired);
        }

        return await RevokeAsync(db, revoker, clock, id, g => g.UserId == userId, AgentGrant.ReasonPerson, userId, http.RequestAborted);
    }

    public static async Task<IResult> RevokeOrgAsync(
        Guid id, HttpContext http, AuthDbContext db, MembershipReader memberships, AgentGrantRevoker revoker, TimeProvider clock)
    {
        var access = await CompanyAccess.AuthorizeAsync(http, memberships, [PermissionCatalog.MembersManage]);
        if (access.Failure is { } failure)
        {
            return failure;
        }

        var companyId = access.Caller!.CompanyId;
        return await RevokeAsync(db, revoker, clock, id, g => g.CompanyId == companyId, AgentGrant.ReasonAdmin, access.Caller.UserId, http.RequestAborted);
    }

    private static async Task<IResult> RevokeAsync(
        AuthDbContext db, AgentGrantRevoker revoker, TimeProvider clock, Guid id, Expression<Func<AgentGrant, bool>> scope,
        string reason, Guid actor, CancellationToken cancellationToken)
    {
        var now = StorableTime.Now(clock);
        if (!await AgentGrants.Live(db.AgentGrants.Where(scope), db, now).AnyAsync(g => g.Id == id, cancellationToken))
        {
            return ApiResults.NotFound();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await revoker.RevokeAsync(id, reason, actor, audited: true, cancellationToken))
        {
            return ApiResults.NotFound();
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ApiResults.NoContent();
    }

    private static async Task<IReadOnlyList<AgentGrantView>> ViewsAsync(
        AuthDbContext db, ManifestHolder manifest, TimeProvider clock, Expression<Func<AgentGrant, bool>> scope,
        bool withMember, CancellationToken cancellationToken)
    {
        var now = StorableTime.Now(clock);
        var rows = await AgentGrants.Live(db.AgentGrants.AsNoTracking().Where(scope), db, now)
            .OrderByDescending(g => g.CreatedAt)
            .Select(g => new
            {
                Grant = g,
                Client = db.AgentClients.Single(c => c.ApplicationId == g.ApplicationId),
                OrgName = db.Companies.Where(c => c.Id == g.CompanyId).Select(c => c.Name).Single(),
                Email = db.Users.Where(u => u.Id == g.UserId).Select(u => u.Email).Single(),
            })
            .ToListAsync(cancellationToken);
        var catalog = AgentScopes.ProductPermissions(manifest.Current);
        return [.. rows.Select(r => new AgentGrantView(
            r.Grant.Id,
            new AgentGrantClient(r.Client.ClientId, r.Client.Name, r.Client.Method,
                r.Client.Method == AgentClient.MetadataDocument ? new Uri(r.Client.ClientId).IdnHost : null),
            r.Grant.CompanyId, r.OrgName, r.Grant.Resource, [.. r.Grant.Permissions.Where(p => catalog.Contains(p, StringComparer.Ordinal))],
            r.Grant.CreatedAt, r.Grant.LastUsedAt, r.Grant.ExpiresAt,
            withMember ? new AgentGrantMember(r.Grant.UserId, r.Email!) : null))];
    }
}
