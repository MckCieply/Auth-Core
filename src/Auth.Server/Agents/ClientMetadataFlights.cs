using System.Collections.Concurrent;

namespace Auth.Server.Agents;

/// <summary>
/// One resolve per metadata URL at a time, in the whole process (spec 0023, Client ID Metadata Documents: parallel requests for one URL
/// cause one fetch). The fetcher shares the HTTP fetch, but the database lookups before it can still be running in a second caller when the
/// first fetch ends; sharing the whole resolve closes that gap. A caller that arrives after the resolve has ended runs its own, finds the
/// stored copy and fetches nothing. A singleton.
/// </summary>
public sealed class ClientMetadataFlights(IServiceScopeFactory scopes, IHostApplicationLifetime lifetime)
{
    private readonly ConcurrentDictionary<string, Lazy<Task<string?>>> _inFlight = new(StringComparer.Ordinal);
    private int _joined;

    /// <summary>Callers that joined a resolve already running, since the start. For tests.</summary>
    internal int Joined => Volatile.Read(ref _joined);

    internal int InFlight => _inFlight.Count;

    /// <summary>
    /// Takes or joins the resolve of <paramref name="clientId"/>. The join is made before the first await, so a caller never misses a resolve
    /// that started before it. The shared work has its own scope and the host's stopping token, never a caller's: a caller that leaves
    /// (<paramref name="cancellationToken"/>) stops waiting and nothing else. The cap on clients per address prefix is counted once per
    /// resolve, with the prefix of the caller that started it: one resolve creates at most one client. A caller that joins gets that count's
    /// answer too, so while the starter's prefix is at its cap a joiner from another prefix gets <c>temporarily_unavailable</c> for the same
    /// URL until the resolve ends (the cap check comes before the fetch, so the window is short, and the joiner can ask again).
    /// </summary>
    public Task<string?> RunAsync(string clientId, string? prefix, CancellationToken cancellationToken)
    {
        var mine = new Lazy<Task<string?>>(() => ResolveAsync(clientId, prefix));
        var shared = _inFlight.GetOrAdd(clientId, mine);
        if (!ReferenceEquals(shared, mine))
        {
            Interlocked.Increment(ref _joined);
        }

        return shared.Value.WaitAsync(cancellationToken);
    }

    private async Task<string?> ResolveAsync(string clientId, string? prefix)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<ClientMetadataResolver>()
                .ResolveOnceAsync(clientId, prefix, lifetime.ApplicationStopping);
        }
        finally
        {
            _inFlight.TryRemove(clientId, out _);
        }
    }
}
