using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Auth.Server.Agents;

public sealed record FetchedDocument(JsonElement Body, TimeSpan Lifetime);

/// <summary>
/// Spec 0023 → Client ID Metadata Documents, steps 1 and 5: one GET through the guarded client, 5 seconds, 5 KiB, 200 and application/json,
/// no content encoding; at most 8 at once in the process (the wait for a slot counts in the 5 seconds) and one per URL; a failure remembered 5 minutes per URL. A singleton.
/// </summary>
public sealed partial class ClientMetadataFetcher(IHttpClientFactory clients, TimeProvider clock, ILogger<ClientMetadataFetcher> logger) : IDisposable
{
    public const int MaxBytes = 5 * 1024;
    public const int MaxConcurrent = 8;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan FailureMemory = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan DefaultLifetime = TimeSpan.FromHours(1);
    private static readonly TimeSpan MinLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaxLifetime = TimeSpan.FromHours(24);

    private readonly SemaphoreSlim _slots = new(MaxConcurrent);
    private readonly ConcurrentDictionary<string, Lazy<Task<FetchedDocument?>>> _inFlight = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _failedUntil = new(StringComparer.Ordinal);

    /// <summary>
    /// The most failed URLs remembered at once, and the most that can be remembered and in flight together: a fetch that runs can add one entry,
    /// so a new URL is admitted only while the entries and the fetches in flight leave it a place. Past that the fetch is refused, never an
    /// entry evicted, so attacker-chosen URLs can neither grow the memory nor flush it.
    /// </summary>
    internal const int MaxRemembered = 10_000;

    private readonly Lock _admission = new();
    private long _lastSweepTicks;

    internal int RememberedFailures => _failedUntil.Count;

    private int _sweeps;

    /// <summary>Full sweeps of the failure memory since the start. For tests.</summary>
    internal int Sweeps => Volatile.Read(ref _sweeps);

    /// <summary>The document, or <see langword="null"/> for any failure. The fetch is shared and is not cancelled by one waiter leaving.</summary>
    public async Task<FetchedDocument?> FetchAsync(string url, CancellationToken cancellationToken)
    {
        if (_failedUntil.TryGetValue(url, out var until))
        {
            if (clock.GetUtcNow() < until)
            {
                return null;
            }

            _failedUntil.TryRemove(new KeyValuePair<string, DateTimeOffset>(url, until));
        }

        Lazy<Task<FetchedDocument?>>? shared;
        lock (_admission)
        {
            if (!_inFlight.TryGetValue(url, out shared))
            {
                if (_failedUntil.Count + _inFlight.Count >= MaxRemembered)
                {
                    SweepExpired();
                    if (_failedUntil.Count + _inFlight.Count >= MaxRemembered)
                    {
                        return null;   // no place left for a failure: no fetch, and the memory does not grow
                    }
                }

                shared = new Lazy<Task<FetchedDocument?>>(() => FetchOnceAsync(url));
                _inFlight[url] = shared;
            }
        }

        return await shared.Value.WaitAsync(cancellationToken);
    }

    /// <summary>At most one full pass a second: while the memory is full of live entries, a flood of new URLs must not each walk every entry.</summary>
    private void SweepExpired()
    {
        var now = clock.GetUtcNow();
        var elapsed = now.UtcTicks - _lastSweepTicks;
        if (elapsed is >= 0 and < TimeSpan.TicksPerSecond)
        {
            return;
        }

        _lastSweepTicks = now.UtcTicks;
        Interlocked.Increment(ref _sweeps);
        foreach (var entry in _failedUntil)
        {
            if (entry.Value <= now)
            {
                _failedUntil.TryRemove(entry);
            }
        }
    }

    private async Task<FetchedDocument?> FetchOnceAsync(string url)
    {
        try
        {
            var (fetched, busy) = await FetchGuardedAsync(url);
            if (fetched is not null)
            {
                _failedUntil.TryRemove(url, out _);
            }
            else if (!busy)
            {
                _failedUntil[url] = clock.GetUtcNow() + FailureMemory;
            }

            // A fetch that found no slot is not remembered as a failed URL: the host did not fail, the server was busy, and the
            // next caller may try again. It is refused like a timeout (null).
            return fetched;
        }
        finally
        {
            _inFlight.TryRemove(url, out _);
        }
    }

    /// <summary>The document or null, and whether the null is only "no fetch slot in time" (not the host's failure).</summary>
    private async Task<(FetchedDocument? Document, bool Busy)> FetchGuardedAsync(string url)
    {
        // The clock's own timer: the 5 seconds are the host's TimeProvider, so a test moves them with the fake clock.
        // One budget for the whole fetch: the wait for a slot counts in it, and the network gets what is left.
        using var timeout = new CancellationTokenSource(Timeout, clock);
        try
        {
            await _slots.WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            LogBusy(logger);
            return (null, true);   // nothing acquired, so nothing to release
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await clients.CreateClient(MetadataHttpClient.Name)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

            var content = response.Content.Headers;
            if (response.StatusCode != HttpStatusCode.OK
                || content.ContentEncoding.Any(e => !string.Equals(e, "identity", StringComparison.OrdinalIgnoreCase))
                || !string.Equals(content.ContentType?.MediaType, "application/json", StringComparison.OrdinalIgnoreCase)
                || content.ContentLength is > MaxBytes)
            {
                LogRefused(logger, (int)response.StatusCode);
                return (null, false);
            }

            var body = await ReadAtMostAsync(await response.Content.ReadAsStreamAsync(timeout.Token), timeout.Token);
            if (body is null)
            {
                LogRefused(logger, (int)response.StatusCode);
                return (null, false);
            }

            using var document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 8 });
            return (document.RootElement.ValueKind == JsonValueKind.Object
                ? new FetchedDocument(document.RootElement.Clone(), LifetimeOf(response.Headers.CacheControl))
                : null, false);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException or JsonException)
        {
            var reason = exception.GetType().Name;
            LogFailed(logger, reason);
            return (null, false);
        }
        finally
        {
            _slots.Release();
        }
    }

    public void Dispose() => _slots.Dispose();

    private static async Task<byte[]?> ReadAtMostAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxBytes)
            {
                return null;
            }
        }

        return buffer.ToArray();
    }

    internal static TimeSpan LifetimeOf(CacheControlHeaderValue? cacheControl) =>
        cacheControl?.MaxAge is { } maxAge
            ? TimeSpan.FromTicks(Math.Clamp(maxAge.Ticks, MinLifetime.Ticks, MaxLifetime.Ticks))
            : DefaultLifetime;

    // The URL is not logged: it was named by an anonymous caller.
    [LoggerMessage(Level = LogLevel.Information, Message = "A client metadata document was refused (HTTP {Status}).")]
    private static partial void LogRefused(ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Information, Message = "A client metadata fetch found no free slot within its 5 seconds.")]
    private static partial void LogBusy(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "A client metadata document could not be fetched ({Reason}).")]
    private static partial void LogFailed(ILogger logger, string reason);
}
