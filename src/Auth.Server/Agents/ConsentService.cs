using Auth.Infrastructure.Persistence;
using Auth.Server.Email;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → The approval API: finding a request by its handle, and the binding to one browser (the cookie) and one account (the first
/// successful call, M6). Each binding is one conditional update, so two accounts racing for one request cannot both win.
/// </summary>
public sealed class ConsentService(AuthDbContext db, McpFeature feature, TimeProvider clock)
{
    public static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The undecided, unexpired request of this handle, untracked; or null (<c>404 not_found</c>). Also null while <c>self_registration</c>
    /// is off and the request's client registered itself: a request pending across the restart is not shown, approved or denied.
    /// </summary>
    public async Task<PendingAgentRequest?> FindAsync(string handle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(handle);

        var hash = AgentSecrets.Hash(handle);
        var now = StorableTime.Now(clock);
        var request = await db.PendingAgentRequests.AsNoTracking()
            .SingleOrDefaultAsync(r => r.HandleHash == hash && r.Decision == null && r.ExpiresAt > now, cancellationToken);
        if (request is not null && !feature.Option.SelfRegistration
            && await db.AgentClients.AsNoTracking().AnyAsync(
                c => c.ApplicationId == request.ApplicationId && (c.Method == AgentClient.Dynamic || c.Method == AgentClient.MetadataDocument),
                cancellationToken))
        {
            return null;
        }

        return request;
    }

    /// <summary>
    /// Whether the request belongs to this browser and this account: its cookie matches, and the request was already bound to the account or
    /// is bound to it now. Otherwise <c>403 request_not_yours</c>.
    /// </summary>
    public async Task<bool> OwnsAsync(HttpContext http, PendingAgentRequest request, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(request);

        if (!BindingCookies.IsOwnedBy(http.Request, request))
        {
            return false;
        }

        if (request.UserId is { } bound)
        {
            return bound == userId;
        }

        await db.PendingAgentRequests
            .Where(r => r.Id == request.Id && r.UserId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.UserId, userId), cancellationToken);
        var owner = await db.PendingAgentRequests.AsNoTracking().Where(r => r.Id == request.Id).Select(r => r.UserId).SingleAsync(cancellationToken);
        return owner == userId;
    }

    /// <summary>
    /// Records the decision with a new ticket, if the request is still undecided, unexpired and this account's. One conditional update:
    /// <see langword="null"/> when another call decided first (<c>404</c>). The ticket is returned once and only its hash is stored.
    /// </summary>
    public async Task<string?> DecideAsync(
        PendingAgentRequest request, Guid userId, string decision, Guid? companyId, string[]? permissions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = StorableTime.Now(clock);
        var ticket = AgentSecrets.New();
        var hash = AgentSecrets.Hash(ticket);
        var changed = await db.PendingAgentRequests
            .Where(r => r.Id == request.Id && r.Decision == null && r.UserId == userId && r.ExpiresAt > now)
            .ExecuteUpdateAsync(
                s => s.SetProperty(r => r.Decision, decision)
                    .SetProperty(r => r.CompanyId, companyId)
                    .SetProperty(r => r.ApprovedPermissions, permissions)
                    .SetProperty(r => r.TicketHash, hash)
                    .SetProperty(r => r.TicketExpiresAt, now + TicketLifetime),
                cancellationToken);
        return changed == 1 ? ticket : null;
    }

    /// <summary>D56: the issuer's own authorize path, the stored parameters, and the ticket. Never a URL the caller gave.</summary>
    public string RedirectTo(PendingAgentRequest request, string ticket)
    {
        ArgumentNullException.ThrowIfNull(request);

        var values = JsonSerializer.Deserialize<Dictionary<string, string>>(request.Parameters)!;
        var pairs = AuthorizeParameters.Names.Where(values.ContainsKey)
            .Select(n => KeyValuePair.Create(n, (string?)values[n]))
            .Append(KeyValuePair.Create(AuthorizeParameters.Approval, (string?)ticket));
        return QueryHelpers.AddQueryString(feature.Issuer + "/oauth/authorize", pairs);
    }
}
