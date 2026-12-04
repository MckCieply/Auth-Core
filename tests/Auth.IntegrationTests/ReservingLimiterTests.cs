using Auth.Server.ApiKeys;
using Microsoft.Extensions.Time.Testing;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → Limits: the reserving limiter of the refusal limit and of the verifier limit (criterion 13, unit part).</summary>
public sealed class ReservingLimiterTests
{
    // 2026-01-01T00:00:00Z: a multiple of ten seconds, so a segment starts exactly here.
    private static readonly DateTimeOffset Start = DateTimeOffset.FromUnixTimeSeconds(1_767_225_600);

    private readonly FakeTimeProvider _clock = new(Start);

    [Fact]
    public void Exactly_the_limit_is_reserved_and_the_next_is_refused_with_the_time_to_wait()
    {
        var limiter = new ReservingLimiter(_clock);
        for (var i = 0; i < 10; i++)
        {
            Assert.True(limiter.TryReserve("203.0.113.9", 10).Allowed, $"reservation {i + 1}");
        }

        var refused = limiter.TryReserve("203.0.113.9", 10);

        Assert.False(refused.Allowed);
        Assert.Equal(60, refused.RetryAfterSeconds);
        Assert.False(refused.Overflow);
    }

    [Fact]
    public void A_refund_gives_the_slot_back()
    {
        var limiter = new ReservingLimiter(_clock);
        for (var i = 0; i < 100; i++)
        {
            var reservation = limiter.TryReserve("203.0.113.9", 10);
            Assert.True(reservation.Allowed, $"reservation {i + 1}");
            limiter.Refund(reservation);
        }

        Assert.True(limiter.TryReserve("203.0.113.9", 10).Allowed);
    }

    [Fact]
    public void A_refund_after_its_segment_left_the_window_gives_nothing_back()
    {
        var limiter = new ReservingLimiter(_clock);
        var early = limiter.TryReserve("a", 10);
        _clock.Advance(TimeSpan.FromSeconds(61));
        for (var i = 0; i < 10; i++)
        {
            Assert.True(limiter.TryReserve("a", 10).Allowed);
        }

        limiter.Refund(early);   // its segment is gone: no room is made
        limiter.Refund(limiter.TryReserve("a", 10));   // a refused reservation is not refunded either

        Assert.False(limiter.TryReserve("a", 10).Allowed);
    }

    [Fact]
    public void The_window_slides_and_partitions_are_independent()
    {
        var limiter = new ReservingLimiter(_clock);
        for (var i = 0; i < 10; i++)
        {
            limiter.TryReserve("a", 10);
        }

        Assert.True(limiter.TryReserve("b", 10).Allowed);
        _clock.Advance(TimeSpan.FromSeconds(59));
        Assert.False(limiter.TryReserve("a", 10).Allowed);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(limiter.TryReserve("a", 10).Allowed);
    }

    [Fact]
    public void Past_the_cap_new_partitions_share_the_overflow_partition()
    {
        var limiter = new ReservingLimiter(_clock, maxPartitions: 2);
        limiter.TryReserve("a", 10);
        limiter.TryReserve("b", 10);

        var third = limiter.TryReserve("c", 3);
        limiter.TryReserve("d", 3);
        limiter.TryReserve("e", 3);
        var sixth = limiter.TryReserve("f", 3);

        Assert.True(third.Overflow);
        Assert.Equal(ReservingLimiter.OverflowPartition, third.Partition);
        Assert.False(sixth.Allowed);
        Assert.Equal(3, limiter.PartitionCount);
    }

    [Fact]
    public void Idle_partitions_are_swept()
    {
        var limiter = new ReservingLimiter(_clock);
        limiter.TryReserve("a", 10);
        _clock.Advance(TimeSpan.FromMinutes(2));

        limiter.TryReserve("b", 10);

        Assert.Equal(1, limiter.PartitionCount);
    }

    [Fact]
    public async Task Two_hundred_parallel_reservations_pass_the_limit_ten_times()
    {
        // Twenty rounds, one partition each: a missing lock loses a race only now and then, so one round proves little.
        var limiter = new ReservingLimiter(_clock);
        for (var round = 0; round < 20; round++)
        {
            var partition = "203.0.113." + round;
            using var start = new ManualResetEventSlim();
            var tasks = Enumerable.Range(0, 200)
                .Select(_ => Task.Run(() =>
                {
                    start.Wait(TestContext.Current.CancellationToken);
                    return limiter.TryReserve(partition, 10).Allowed;
                }))
                .ToList();
            start.Set();

            var results = await Task.WhenAll(tasks);

            Assert.Equal(10, results.Count(allowed => allowed));
        }
    }

    [Fact]
    public void The_dedup_records_a_key_once_a_minute_and_keys_apart()
    {
        var dedup = new KeyedAuditDedup(_clock);

        Assert.True(dedup.ShouldRecord("203.0.113.9"));
        Assert.False(dedup.ShouldRecord("203.0.113.9"));
        Assert.True(dedup.ShouldRecord("203.0.113.10"));
        _clock.Advance(TimeSpan.FromSeconds(60));
        Assert.True(dedup.ShouldRecord("203.0.113.9"));
    }

    [Fact]
    public void The_limits_hold_four_separate_instances()
    {
        var limits = new ApiKeyLimits(_clock);

        for (var i = 0; i < 10; i++)
        {
            limits.Refusals.TryReserve("a", 10);
        }

        Assert.True(limits.WrongVerifier.TryReserve("a", 10).Allowed);
        Assert.True(limits.RefusalLimitAudit.ShouldRecord("a"));
        Assert.True(limits.VerifierAudit.ShouldRecord("a"));
    }
}
