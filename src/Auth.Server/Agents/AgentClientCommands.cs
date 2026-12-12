using Auth.Infrastructure.Persistence;
using Auth.Server.Audit;
using Auth.Server.Email;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.Server.Agents;

/// <summary>One line of list-clients. BlockedHost: the blocked host that covers the client, when no block by id does.</summary>
public sealed record AgentClientLine(
    string ClientId, string Method, string Name, string? VerifiedHost, string RedirectHosts, DateTimeOffset RegisteredAt, DateTimeOffset? LastUsedAt,
    int ActiveGrants, DateTimeOffset? BlockedAt, string? BlockedHost);

/// <summary>Spec 0023, Operator commands. Run from the CLI, whatever the manifest says (add-client works with self-registration off).</summary>
public sealed class AgentClientCommands(
    AuthDbContext db, AgentClientStore clients, AgentGrantRevoker revoker, OpenIddict.Abstractions.IOpenIddictApplicationManager applications,
    AuditLog audit, TimeProvider clock)
{
    public async Task<Outcome<string>> AddAsync(string name, IReadOnlyList<string> redirectUris, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(redirectUris);

        if (ClientNameRule.Normalize(name) is not { } normalized)
        {
            return Outcome.Fail<string>(AgentErrors.InvalidClientMetadata);
        }

        if (redirectUris.Count is 0 or > RedirectUriRule.MaxCount || redirectUris.Any(u => !RedirectUriRule.IsAllowed(u, webClient: false)))
        {
            return Outcome.Fail<string>(AgentErrors.InvalidRedirectUri);
        }

        var clientId = RegistrationEndpoint.NewClientId();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await clients.CreateAsync(new NewAgentClient(clientId, AgentClient.Operator, normalized, null, redirectUris, null, null), cancellationToken);
        audit.Stage(new AuditEntry
        {
            Kind = AuditKinds.AgentClientAdded,
            Details = new Dictionary<string, object?> { ["client_id"] = clientId, ["name"] = normalized },
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Outcome.Ok(clientId);
    }

    public async Task<IReadOnlyList<AgentClientLine>> ListAsync(bool blockedOnly, CancellationToken cancellationToken)
    {
        var now = StorableTime.Now(clock);
        var blockedHosts = (await db.AgentClientHostBlocks.AsNoTracking().Select(b => b.Host).ToListAsync(cancellationToken))
            .Select(AgentClientStore.NormalizeHost).ToHashSet(StringComparer.Ordinal);
        var active = (await AgentGrants.Live(db.AgentGrants.AsNoTracking(), db, now)
                .GroupBy(g => g.ApplicationId)
                .Select(g => new { ApplicationId = g.Key, Count = g.Count() })
                .ToListAsync(cancellationToken))
            .ToDictionary(g => g.ApplicationId, g => g.Count, StringComparer.Ordinal);
        var rows = (await db.AgentClients.AsNoTracking().OrderByDescending(c => c.RegisteredAt).ToListAsync(cancellationToken))
            .Select(c => new { Client = c, Active = active.GetValueOrDefault(c.ApplicationId) })
            .ToList();
        var lines = new List<AgentClientLine>();
        foreach (var row in rows)
        {
            var application = await applications.FindByIdAsync(row.Client.ApplicationId, cancellationToken);
            var uris = application is null ? [] : await applications.GetRedirectUrisAsync(application, cancellationToken);
            var verified = row.Client.Method == AgentClient.MetadataDocument ? AgentClientStore.NormalizeHost(new Uri(row.Client.ClientId).IdnHost) : null;
            List<string> hosts = [.. uris.Select(u => AgentClientStore.NormalizeHost(new Uri(u).IdnHost)).Distinct(StringComparer.Ordinal)];
            var blockedHost = AgentClientStore.CoveredHosts(row.Client, uris)
                .Select(covered => blockedHosts.Order(StringComparer.Ordinal).FirstOrDefault(entry => AgentClientStore.Covers(entry, covered)))
                .FirstOrDefault(entry => entry is not null);
            if (blockedOnly && row.Client.BlockedAt is null && blockedHost is null)
            {
                continue;
            }

            lines.Add(new AgentClientLine(
                row.Client.ClientId, row.Client.Method, row.Client.Name, verified, string.Join(',', hosts),
                row.Client.RegisteredAt, row.Client.LastUsedAt, row.Active, row.Client.BlockedAt, blockedHost));
        }

        return lines;
    }

    /// <summary>
    /// One transaction per command. Locks each covered client's row, then its grants (spec 0023, Lock order). A host block adds the
    /// host row and ends the grants of the clients it covers; it does not set BlockedAt on them (the host row is what refuses them, at
    /// both endpoints, through AgentClientStore.IsBlockedAsync and AgentClientResolver), so removing the host row is the whole unblock.
    /// </summary>
    public async Task<Outcome<int>> BlockAsync(string? clientId, string? host, CancellationToken cancellationToken)
    {
        var now = StorableTime.Now(clock);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        int revoked;
        if (host is not null)
        {
            if (!AgentClientStore.TryNormalizeHost(host, out var lowered))
            {
                return Outcome.Fail<int>(AgentErrors.InvalidRequest);
            }

            // After the normalization, so "localhost.", "LOCALHOST" and "[::1]" are the loopback hosts too.
            if (RedirectUriRule.IsLoopbackHost(lowered) || lowered == "::1")
            {
                return Outcome.Fail<int>(AgentErrors.LoopbackHost);
            }

            // A host of one label would cover every name under it; refused after the loopback check, with its own code.
            if (AgentClientStore.IsSingleLabel(lowered))
            {
                return Outcome.Fail<int>(AgentErrors.SingleLabelHost);
            }

            var known = await db.AgentClientHostBlocks.AsNoTracking().Select(b => b.Host).ToListAsync(cancellationToken);
            if (!known.Any(entry => AgentClientStore.NormalizeHost(entry) == lowered))
            {
                db.AgentClientHostBlocks.Add(new AgentClientHostBlock { Host = lowered, BlockedAt = now });
            }

            revoked = 0;
            foreach (var applicationId in await clients.ClientsOnHostAsync(lowered, cancellationToken))
            {
                revoked += await EndGrantsAsync(applicationId, setBlockedAt: null, cancellationToken);
            }

            Stage(AuditKinds.AgentClientBlocked, "host", lowered, revoked);
        }
        else
        {
            if (await clients.FindByClientIdAsync(clientId!, cancellationToken) is not { } client)
            {
                return Outcome.Fail<int>(TenancyErrors.NotFound);
            }

            revoked = await EndGrantsAsync(client.ApplicationId, setBlockedAt: now, cancellationToken);
            Stage(AuditKinds.AgentClientBlocked, "client_id", client.ClientId, revoked);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Outcome.Ok(revoked);
    }

    /// <summary>Removes the block only (Removed false when another entry covers a host with none of its own; Covering names an entry that still covers it). Revoked grants stay revoked. A client blocked by its id stays blocked after a host unblock.</summary>
    public async Task<Outcome<(string? Covering, bool Removed)>> UnblockAsync(string? clientId, string? host, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        string? stillCovering = null;
        if (host is not null)
        {
            if (!AgentClientStore.TryNormalizeHost(host, out var lowered))
            {
                return Outcome.Fail<(string? Covering, bool Removed)>(AgentErrors.InvalidRequest);
            }

            var all = await db.AgentClientHostBlocks.AsNoTracking().Select(b => b.Host).ToListAsync(cancellationToken);
            var entries = all.Where(entry => AgentClientStore.NormalizeHost(entry) == lowered).ToList();
            if (entries.Count == 0)
            {
                // Spec 0023, A10: the host is not an entry of its own. When another entry covers it, say which and remove nothing.
                var covering = all.Select(AgentClientStore.NormalizeHost).Where(entry => AgentClientStore.Covers(entry, lowered)).Order(StringComparer.Ordinal).FirstOrDefault();
                return covering is null ? Outcome.Fail<(string? Covering, bool Removed)>(TenancyErrors.NotFound) : Outcome.Ok<(string? Covering, bool Removed)>((covering, false));
            }

            if (await db.AgentClientHostBlocks.Where(b => entries.Contains(b.Host)).ExecuteDeleteAsync(cancellationToken) == 0)
            {
                return Outcome.Fail<(string? Covering, bool Removed)>(TenancyErrors.NotFound);
            }

            Stage(AuditKinds.AgentClientUnblocked, "host", lowered, null);

            // The entry is gone, but another one may still cover the host (A10): the command says so.
            stillCovering = all.Select(AgentClientStore.NormalizeHost).Where(entry => entry != lowered && AgentClientStore.Covers(entry, lowered))
                .Order(StringComparer.Ordinal).FirstOrDefault();
        }
        else
        {
            if (await db.AgentClients.Where(c => c.ClientId == clientId && c.BlockedAt != null)
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.BlockedAt, (DateTimeOffset?)null), cancellationToken) == 0)
            {
                return Outcome.Fail<(string? Covering, bool Removed)>(TenancyErrors.NotFound);
            }

            Stage(AuditKinds.AgentClientUnblocked, "client_id", clientId!, null);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Outcome.Ok<(string? Covering, bool Removed)>((stillCovering, true));
    }

    private async Task<int> EndGrantsAsync(string applicationId, DateTimeOffset? setBlockedAt, CancellationToken cancellationToken)
    {
        await db.AgentClients.FromSql($"""SELECT * FROM "AgentClients" WHERE "ApplicationId" = {applicationId} FOR UPDATE""")
            .AsNoTracking()
            .SingleAsync(cancellationToken);
        if (setBlockedAt is { } now)
        {
            await db.AgentClients.Where(c => c.ApplicationId == applicationId && c.BlockedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.BlockedAt, now), cancellationToken);
        }

        var grants = await db.AgentGrants.AsNoTracking().Where(g => g.ApplicationId == applicationId && g.RevokedAt == null)
            .OrderBy(g => g.Id).Select(g => g.Id)
            .ToListAsync(cancellationToken);
        var revoked = 0;
        foreach (var id in grants)
        {
            revoked += await revoker.RevokeAsync(id, AgentGrant.ReasonClientBlocked, null, audited: true, cancellationToken) ? 1 : 0;
        }

        return revoked;
    }

    private void Stage(string kind, string key, string value, int? grantsRevoked)
    {
        var details = new Dictionary<string, object?> { [key] = value };
        if (grantsRevoked is { } count)
        {
            details["grants_revoked"] = count;
        }

        audit.Stage(new AuditEntry { Kind = kind, Details = details });
    }
}
