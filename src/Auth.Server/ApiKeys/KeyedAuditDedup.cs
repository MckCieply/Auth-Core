using System.Collections.Concurrent;

namespace Auth.Server.ApiKeys;

/// <summary>
/// At most one audit row per key per minute (spec 0020 → Limits): the <c>rate_limit.hit</c> of the refusal limit and the
/// <c>invalid_verifier</c> row each use an instance of their own, so one never suppresses the other or a row of spec 0008. The same rules
/// as <see cref="RateLimiting.RateLimitAudit"/>: the monotonic clock, entries older than a minute forgotten once a minute.
/// </summary>
public sealed class KeyedAuditDedup(TimeProvider clock)
{
    private const long WindowMilliseconds = 60_000;

    private readonly ConcurrentDictionary<string, long> _recorded = new(StringComparer.Ordinal);
    private readonly long _started = clock.GetTimestamp();
    private long _lastSweep;

    public bool ShouldRecord(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var now = (long)clock.GetElapsedTime(_started).TotalMilliseconds;
        SweepIfDue(now);
        while (true)
        {
            if (_recorded.TryGetValue(key, out var seen))
            {
                if (now - seen < WindowMilliseconds)
                {
                    return false;
                }

                if (_recorded.TryUpdate(key, now, seen))
                {
                    return true;
                }
            }
            else if (_recorded.TryAdd(key, now))
            {
                return true;
            }
        }
    }

    private void SweepIfDue(long now)
    {
        var last = Interlocked.Read(ref _lastSweep);
        if (now - last < WindowMilliseconds || Interlocked.CompareExchange(ref _lastSweep, now, last) != last)
        {
            return;
        }

        foreach (var (key, seen) in _recorded)
        {
            if (now - seen >= WindowMilliseconds)
            {
                _recorded.TryRemove(new KeyValuePair<string, long>(key, seen));
            }
        }
    }
}
