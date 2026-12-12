using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.Server.Email;
using Auth.Server.Network;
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

    // A third seed beside the address lock's 0 and the identity lock's 1: the one lock of the caps is a hash space of its own.
    private const long CapLockSeed = 2;

    /// <summary>
    /// The prefix a dynamic client is counted under: an IPv4 address as its <c>/32</c>, an IPv6 address as its <c>/64</c> (spec 0023, Storage),
    /// or <see cref="ClientAddress.Unknown"/> when the request has no address.
    /// </summary>
    public static string PrefixOf(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);

        var partition = ClientAddress.PartitionOf(http);
        return partition == ClientAddress.Unknown || partition.EndsWith("/64", StringComparison.Ordinal) ? partition : partition + "/32";
    }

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
        return blocked.Any(entry => Covers(entry, wanted));
    }

    /// <summary>
    /// Spec 0023, A10: whether a host block entry covers a host. The entry covers itself and every name that ends in ".entry"; an IP address
    /// (the entry or the host) is compared exactly and covers nothing else. Both sides are normalized here.
    /// </summary>
    public static bool Covers(string entry, string host)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(host);

        var block = NormalizeHost(entry);
        var wanted = NormalizeHost(host);
        return wanted == block || (!IsAddress(block) && !IsAddress(wanted) && wanted.EndsWith("." + block, StringComparison.Ordinal));
    }

    private static bool IsAddress(string host) => System.Net.IPAddress.TryParse(host.Trim('[', ']'), out _);

    /// <summary>A host of one label (<c>com</c>, <c>internal</c>) cannot be blocked: it would cover every name under it. An address has no labels to count.</summary>
    public static bool IsSingleLabel(string normalizedHost) => !IsAddress(normalizedHost) && !normalizedHost.Contains('.', StringComparison.Ordinal);

    /// <summary>The one form of a host every comparison uses: lower case, one trailing dot removed (what <see cref="Uri.IdnHost"/> gives otherwise).</summary>
    public static string NormalizeHost(string host)
    {
        ArgumentNullException.ThrowIfNull(host);

        var lowered = host.ToLowerInvariant();
        return lowered.EndsWith('.') ? lowered[..^1] : lowered;
    }

    /// <summary>
    /// The operator's <c>--host</c> in the form the endpoints compare: a bare DNS name, IPv4 address or IPv6 address (brackets allowed), IDN as
    /// punycode, lower case, no trailing dot. False for anything else (a port, a path, a scheme, userinfo, an empty value).
    /// </summary>
    public static bool TryNormalizeHost(string? input, out string host)
    {
        host = "";
        var text = input?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var bracketed = text.Length > 2 && text[0] == '[' && text[^1] == ']';
        var bare = bracketed ? text[1..^1] : text;
        if (!bracketed)
        {
            bare = bare.EndsWith('.') ? bare[..^1] : bare;
        }

        var type = Uri.CheckHostName(bare);
        var isV6 = type == UriHostNameType.IPv6;
        if (type is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6) || (bracketed && !isV6)
            || bare.Contains('/', StringComparison.Ordinal) || bare.Contains('@', StringComparison.Ordinal))
        {
            return false;
        }

        if (!Uri.TryCreate("https://" + (isV6 ? "[" + bare + "]" : bare) + "/", UriKind.Absolute, out var parsed))
        {
            return false;
        }

        host = NormalizeHost(parsed.IdnHost);
        return host.Length > 0;
    }

    /// <summary>
    /// Spec 0023, Operator commands: the one definition of the addresses a host block covers for a client, the metadata URL, the client_uri
    /// and the redirect URIs. The consent page, the token endpoint, the operator commands and list-clients all use it.
    /// </summary>
    public static List<string> CoveredUris(AgentClient client, IEnumerable<string> redirectUris)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(redirectUris);

        var uris = new List<string>();
        if (ClientMetadataUrl.IsMetadataUrl(client.ClientId))
        {
            uris.Add(client.ClientId);
        }

        if (client.ClientUri is not null)
        {
            uris.Add(client.ClientUri);
        }

        uris.AddRange(redirectUris);
        return uris;
    }

    /// <summary>The normalized hosts of <see cref="CoveredUris"/>.</summary>
    public static IEnumerable<string> CoveredHosts(AgentClient client, IEnumerable<string> redirectUris) =>
        CoveredUris(client, redirectUris)
            .Select(u => Uri.TryCreate(u, UriKind.Absolute, out var parsed) ? NormalizeHost(parsed.IdnHost) : null)
            .OfType<string>();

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

    /// <summary>
    /// Counts the two caps and creates the client in one transaction behind one advisory lock, so a burst of registrations cannot all read
    /// "19" and pass. The lock is the only one the transaction takes (the application and the row come after it), so it waits for no other
    /// lock. Null when a cap refuses. A client with no prefix (an operator's) is created without the lock.
    /// </summary>
    public async Task<AgentClient?> CreateWithinCapsAsync(NewAgentClient client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);

        if (client.RegisteredFrom is null)
        {
            return await CreateAsync(client, cancellationToken);
        }

        await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended('agent-client-caps', {CapLockSeed}))", cancellationToken);
        if (await CapRefusalAsync(client.RegisteredFrom, cancellationToken))
        {
            return null;
        }

        var row = await CreateAsync(client, cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return row;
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
    /// Spec 0023, Operator commands: the application ids of the clients a host block covers (<see cref="CoveredUris"/>), in id order so two
    /// concurrent blocks lock client rows in the same order. <paramref name="host"/> is normalized, as <see cref="TryNormalizeHost"/> gives it.
    /// The database narrows the rows by text, so a block reads only the rows that name the host; the exact host is decided after parsing.
    /// </summary>
    public async Task<IReadOnlyList<string>> ClientsOnHostAsync(string host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(host);

        // ILIKE with the host's own LIKE characters escaped (backslash is PostgreSQL's default escape): the match is a plain, case-blind substring.
        // An IPv6 host sits in brackets in a URI. A name also covers its subdomains (A10), so its pattern has no "//" in front: "a.host" holds
        // "host"; the exact decision is made after parsing, so "nothost" read here is dropped there. An address covers nothing else.
        var escaped = host.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
        var pattern = host.Contains(':', StringComparison.Ordinal) ? "%//[" + escaped + "]%" : IsAddress(host) ? "%//" + escaped + "%" : "%" + escaped + "%";
        var rows = await (from c in db.AgentClients.AsNoTracking()
                join a in db.Set<OpenIddictEntityFrameworkCoreApplication>().AsNoTracking() on c.ApplicationId equals a.Id
                where (a.ClientId != null && EF.Functions.ILike(a.ClientId, pattern))
                    || (a.RedirectUris != null && EF.Functions.ILike(a.RedirectUris, pattern))
                    || (c.ClientUri != null && EF.Functions.ILike(c.ClientUri, pattern))
                select new { Client = c, a.RedirectUris })
            .ToListAsync(cancellationToken);
        return [.. rows
            .Where(r => CoveredHosts(r.Client, r.RedirectUris is null ? [] : JsonSerializer.Deserialize<string[]>(r.RedirectUris)!)
                .Any(covered => Covers(host, covered)))
            .Select(r => r.Client.ApplicationId)
            .Order(StringComparer.Ordinal)];
    }

    public Task<AgentClient?> FindByClientIdAsync(string clientId, CancellationToken cancellationToken) =>
        db.AgentClients.SingleOrDefaultAsync(c => c.ClientId == clientId, cancellationToken);

    /// <summary>A client that registered itself (dynamic registration or a metadata document), not one the operator added.</summary>
    public static bool IsSelfRegistered(AgentClient client) => client.Method is AgentClient.Dynamic or AgentClient.MetadataDocument;

    /// <summary>The same, by client id, read without tracking; an unknown client is not self-registered (OpenIddict answers it).</summary>
    public async Task<bool> IsSelfRegisteredAsync(string clientId, CancellationToken cancellationToken)
    {
        var method = await db.AgentClients.AsNoTracking().Where(c => c.ClientId == clientId).Select(c => c.Method).SingleOrDefaultAsync(cancellationToken);
        return method is AgentClient.Dynamic or AgentClient.MetadataDocument;
    }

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
        return await AnyHostBlockedAsync(CoveredUris(client, uris), cancellationToken);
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
