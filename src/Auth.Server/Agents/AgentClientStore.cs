using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.Server.Email;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.EntityFrameworkCore.Models;

namespace Auth.Server.Agents;

public sealed record NewAgentClient(
    string ClientId, string Method, string Name, string? ClientUri, IReadOnlyList<string> RedirectUris, string? RegisteredFrom,
    DateTimeOffset? MetadataExpiresAt);

/// <summary>
/// Spec 0023 → Client registration and Storage: makes the OpenIddict application of an agent's client and its <c>AgentClients</c> row, and
/// answers the two caps and the host blocks.
/// </summary>
public sealed class AgentClientStore(AuthDbContext db, IOpenIddictApplicationManager applications, TimeProvider clock)
{
    public const int PerPrefixCap = 20;
    public const int TotalCap = 1000;

    public static readonly IReadOnlyList<string> ClientPermissions =
    [
        OpenIddictConstants.Permissions.Endpoints.Authorization,
        OpenIddictConstants.Permissions.Endpoints.Token,
        OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
        OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
        OpenIddictConstants.Permissions.ResponseTypes.Code,
    ];

    /// <summary>True when a new client from <paramref name="prefix"/> would pass a cap. Operator clients (prefix null) never count.</summary>
    public async Task<bool> CapRefusalAsync(string? prefix, CancellationToken cancellationToken)
    {
        if (prefix is null)
        {
            return false;
        }

        var counting = db.AgentClients.Where(c => c.RegisteredFrom != null);
        return await counting.CountAsync(c => c.RegisteredFrom == prefix, cancellationToken) >= PerPrefixCap
            || await counting.CountAsync(cancellationToken) >= TotalCap;
    }

    public async Task<bool> IsHostBlockedAsync(string host, CancellationToken cancellationToken)
    {
        // Both sides go through NormalizeHost (lower-case, one trailing dot removed): "agent.example." is the same host as "agent.example",
        // and an entry the operator typed with the dot blocks both. The list is the operator's own and short.
        var wanted = NormalizeHost(host);
        var blocked = await db.AgentClientHostBlocks.AsNoTracking().Select(b => b.Host).ToListAsync(cancellationToken);
        return blocked.Any(entry => NormalizeHost(entry) == wanted);
    }

    private static string NormalizeHost(string host)
    {
        var lowered = host.ToLowerInvariant();
        return lowered.EndsWith('.') ? lowered[..^1] : lowered;
    }

    /// <summary>Whether any redirect URI's host, or the metadata URL's host, is blocked.</summary>
    public async Task<bool> AnyHostBlockedAsync(IEnumerable<string> uris, CancellationToken cancellationToken)
    {
        foreach (var uri in uris)
        {
            if (Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && await IsHostBlockedAsync(parsed.IdnHost, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    public async Task<AgentClient> CreateAsync(NewAgentClient client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);

        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = client.ClientId,
            ClientType = OpenIddictConstants.ClientTypes.Public,
            ConsentType = OpenIddictConstants.ConsentTypes.Explicit,
            DisplayName = client.Name,
        };
        foreach (var permission in ClientPermissions)
        {
            descriptor.Permissions.Add(permission);
        }

        foreach (var redirect in client.RedirectUris)
        {
            descriptor.RedirectUris.Add(new Uri(redirect, UriKind.Absolute));
        }

        // The application and its row are one change: a failure between them must not leave an application without a row. The OpenIddict
        // stores use this request's AuthDbContext, so they join the transaction. A caller that already holds one keeps it.
        await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        var application = await applications.CreateAsync(descriptor, cancellationToken);
        var row = new AgentClient
        {
            ApplicationId = (await applications.GetIdAsync(application, cancellationToken))!,
            ClientId = client.ClientId,
            Method = client.Method,
            Name = client.Name,
            ClientUri = client.ClientUri,
            RegisteredFrom = client.RegisteredFrom,
            RegisteredAt = StorableTime.Now(clock),
            MetadataExpiresAt = client.MetadataExpiresAt,
        };
        db.AgentClients.Add(row);
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return row;
    }

    /// <summary>
    /// Spec 0023, Operator commands: the application ids of the clients a host block covers, a metadata-document client whose id is on
    /// the host and a client with a redirect URI on it. <paramref name="host"/> is lower case, as BlockAsync passes it. The database narrows
    /// the rows by text, so a block reads only the rows that name the host, however many redeemed clients there are; the exact host is
    /// decided after parsing.
    /// </summary>
    public async Task<IReadOnlyList<string>> ClientsOnHostAsync(string host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(host);

        // ILIKE with the host's own LIKE characters escaped (backslash is PostgreSQL's default escape): the match is a plain, case-blind substring.
        var pattern = "%//" + host.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal) + "%";
        var rows = await db.Set<OpenIddictEntityFrameworkCoreApplication>().AsNoTracking()
            .Where(a => db.AgentClients.Any(c => c.ApplicationId == a.Id)
                && ((a.ClientId != null && EF.Functions.ILike(a.ClientId, pattern))
                    || (a.RedirectUris != null && EF.Functions.ILike(a.RedirectUris, pattern))))
            .Select(a => new { a.Id, a.ClientId, a.RedirectUris })
            .ToListAsync(cancellationToken);
        return [.. rows
            .Where(r => OnHost(r.ClientId, host)
                || (r.RedirectUris is not null && JsonSerializer.Deserialize<string[]>(r.RedirectUris)!.Any(u => OnHost(u, host))))
            .Select(r => r.Id!)];
    }

    private static bool OnHost(string? uri, string host) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && string.Equals(parsed.IdnHost, host, StringComparison.Ordinal);

    public Task<AgentClient?> FindByClientIdAsync(string clientId, CancellationToken cancellationToken) =>
        db.AgentClients.SingleOrDefaultAsync(c => c.ClientId == clientId, cancellationToken);

    /// <summary>
    /// Spec 0023 → Operator commands: blocked by its id, or a host block over its metadata host or one of its redirect hosts. Read without
    /// tracking: the grant check later reads the same row under its lock, and a tracked copy from here would answer that read with stale values.
    /// </summary>
    public async Task<bool> IsBlockedAsync(string clientId, CancellationToken cancellationToken)
    {
        var client = await db.AgentClients.AsNoTracking().SingleOrDefaultAsync(c => c.ClientId == clientId, cancellationToken);
        if (client is null)
        {
            return false;   // OpenIddict answers an unknown client
        }

        if (client.BlockedAt is not null)
        {
            return true;
        }

        var application = await applications.FindByIdAsync(client.ApplicationId, cancellationToken);
        var uris = application is null ? [] : await applications.GetRedirectUrisAsync(application, cancellationToken);
        return await AnyHostBlockedAsync(ClientMetadataUrl.IsMetadataUrl(clientId) ? [.. uris, clientId] : uris, cancellationToken);
    }

    /// <summary>
    /// A metadata document fetched again: the application's name and redirect URIs, and the row, in one transaction. RegisteredAt becomes
    /// the fetch time: spec 0023, Storage counts the pruner's hour from the last fetch too (Task 17).
    /// </summary>
    public async Task UpdateFromDocumentAsync(
        AgentClient row, ClientDocument document, DateTimeOffset fetchedAt, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(document);

        await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        var application = await applications.FindByIdAsync(row.ApplicationId, cancellationToken)
            ?? throw new InvalidOperationException("An agent client has no OpenIddict application.");
        var descriptor = new OpenIddictApplicationDescriptor();
        await applications.PopulateAsync(descriptor, application, cancellationToken);
        descriptor.DisplayName = document.Name;
        descriptor.RedirectUris.Clear();
        foreach (var redirect in document.RedirectUris)
        {
            descriptor.RedirectUris.Add(new Uri(redirect, UriKind.Absolute));
        }

        await applications.UpdateAsync(application, descriptor, cancellationToken);
        var tracked = await db.AgentClients.SingleAsync(c => c.ApplicationId == row.ApplicationId, cancellationToken);
        tracked.Name = document.Name;
        tracked.ClientUri = document.ClientUri;
        tracked.MetadataExpiresAt = expiresAt;
        tracked.RegisteredAt = fetchedAt;
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Spec 0023 → Token endpoint: the client's LastUsedAt, written by one conditional update where it is null or older than one minute, so
    /// one client row is written at most once a minute. Callers run it outside any other transaction and log a failure without changing
    /// their answer.
    /// </summary>
    public Task<int> TouchAsync(string applicationId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var before = now - TimeSpan.FromMinutes(1);
        return db.AgentClients
            .Where(c => c.ApplicationId == applicationId && (c.LastUsedAt == null || c.LastUsedAt < before))
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.LastUsedAt, now), cancellationToken);
    }
}
