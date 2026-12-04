using System.Collections.Concurrent;

namespace Auth.Server.ApiKeys;

/// <summary>
/// The outcome of a reservation: whether a slot was taken, the seconds to wait when not, whether the partition was the shared overflow one,
/// and where the slot was taken (the partition and the segment), so that <see cref="ReservingLimiter.Refund"/> gives back exactly that slot.
/// </summary>
public readonly record struct Reservation(bool Allowed, int RetryAfterSeconds, bool Overflow, string Partition, long Segment);

/// <summary>
/// A sliding window of six ten-second segments per partition, like <see cref="RateLimiting.SlidingWindowLimiter"/>, whose slots are
/// reserved before the work they guard and can be given back (spec 0020 → Limits). A slot is reserved under the window's lock, so parallel
/// requests cannot pass the limit together. A refund gives back the slot of its own segment, and only while that segment is still in the
/// window. Time is the clock's monotonic timestamp. Past <see cref="DefaultMaxPartitions"/> partitions, a new one shares
/// <see cref="OverflowPartition"/>; idle partitions are swept once a minute.
/// </summary>
public sealed class ReservingLimiter
{
    public const int DefaultMaxPartitions = 200_000;
    public const string OverflowPartition = "overflow";

    private const int Segments = 6;
    private const long SegmentMilliseconds = 10_000;
    private const long SweepIntervalMilliseconds = 60_000;

    private readonly TimeProvider _clock;
    private readonly int _maxPartitions;
    private readonly ConcurrentDictionary<string, Window> _windows = new(StringComparer.Ordinal);
    private readonly long _started;
    private long _lastSweep;
    private int _count;

    public ReservingLimiter(TimeProvider clock)
        : this(clock, DefaultMaxPartitions)
    {
    }

    internal ReservingLimiter(TimeProvider clock, int maxPartitions)
    {
        ArgumentNullException.ThrowIfNull(clock);

        _clock = clock;
        _maxPartitions = maxPartitions;
        _started = clock.GetTimestamp();
    }

    public int PartitionCount => _windows.Count;

    public Reservation TryReserve(string partition, int limit)
    {
        ArgumentNullException.ThrowIfNull(partition);

        var now = ElapsedMilliseconds();
        SweepIfDue(now);
        while (true)
        {
            var key = partition;
            var overflow = false;
            if (!_windows.TryGetValue(key, out var window))
            {
                overflow = Volatile.Read(ref _count) >= _maxPartitions;
                key = overflow ? OverflowPartition : partition;
                window = _windows.TryGetValue(key, out var existing) ? existing : Add(key);
                if (window is null)
                {
                    continue;   // another request added it, and it was swept at once: look again
                }
            }

            lock (window)
            {
                if (window.Removed)
                {
                    continue;   // swept between the lookup and the lock: take a new one
                }

                var (allowed, retryAfterSeconds, segment) = window.TryReserve(now, limit);
                return new Reservation(allowed, retryAfterSeconds, overflow, key, segment);
            }
        }
    }

    /// <summary>Gives back the slot of an allowed reservation; nothing when it was refused or its segment has left the window.</summary>
    public void Refund(Reservation reservation)
    {
        if (!reservation.Allowed || reservation.Partition is null || !_windows.TryGetValue(reservation.Partition, out var window))
        {
            return;
        }

        lock (window)
        {
            if (!window.Removed)
            {
                window.Refund(reservation.Segment);
            }
        }
    }

    private Window? Add(string key)
    {
        var created = new Window();
        if (_windows.TryAdd(key, created))
        {
            Interlocked.Increment(ref _count);
            return created;
        }

        return _windows.TryGetValue(key, out var existing) ? existing : null;
    }

    private long ElapsedMilliseconds() => (long)_clock.GetElapsedTime(_started).TotalMilliseconds;

    private void SweepIfDue(long now)
    {
        var last = Interlocked.Read(ref _lastSweep);
        if (now - last < SweepIntervalMilliseconds || Interlocked.CompareExchange(ref _lastSweep, now, last) != last)
        {
            return;
        }

        foreach (var (key, window) in _windows)
        {
            lock (window)
            {
                if (window.IsIdle(now))
                {
                    window.Removed = true;
                    if (_windows.TryRemove(new KeyValuePair<string, Window>(key, window)))
                    {
                        Interlocked.Decrement(ref _count);
                    }
                }
            }
        }
    }

    private sealed class Window
    {
        private readonly long[] _ids = new long[Segments];
        private readonly int[] _counts = new int[Segments];
        private long _newest = long.MinValue;

        public Window() => Array.Fill(_ids, long.MinValue);

        public bool Removed { get; set; }

        public bool IsIdle(long now) => _newest <= (now / SegmentMilliseconds) - Segments;

        public (bool Allowed, int RetryAfterSeconds, long Segment) TryReserve(long now, int limit)
        {
            var current = now / SegmentMilliseconds;
            var total = 0;
            for (var i = 0; i < Segments; i++)
            {
                if (_ids[i] > current - Segments)
                {
                    total += _counts[i];
                }
            }

            if (total < limit)
            {
                var slot = (int)(current % Segments);
                if (_ids[slot] != current)
                {
                    _ids[slot] = current;
                    _counts[slot] = 0;
                }

                _counts[slot]++;
                _newest = current;
                return (true, 0, current);
            }

            // Refused. Segments leave the window oldest first; the answer is when enough of them have left.
            var remaining = total;
            for (var id = current - Segments + 1; id <= current; id++)
            {
                var slot = (int)(((id % Segments) + Segments) % Segments);
                if (_ids[slot] != id)
                {
                    continue;
                }

                remaining -= _counts[slot];
                if (remaining < limit)
                {
                    var leavesAt = (id + Segments) * SegmentMilliseconds;
                    return (false, (int)Math.Max(1, (leavesAt - now + 999) / 1000), current);
                }
            }

            return (false, 60, current);
        }

        public void Refund(long segment)
        {
            var slot = (int)(((segment % Segments) + Segments) % Segments);
            if (_ids[slot] == segment && _counts[slot] > 0)
            {
                _counts[slot]--;
            }
        }
    }
}
