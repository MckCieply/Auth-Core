using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>
/// Stands in for the internet behind the metadata client (plan 0023, Task 10). Each URL answers what the test set; an unknown URL is 404.
/// It counts every request and can hold answers until the test releases them.
/// </summary>
public sealed class FakeMetadataServer : HttpMessageHandler
{
    private readonly ConcurrentDictionary<string, Func<CancellationToken, Task<HttpResponseMessage>>> _answers = new(StringComparer.Ordinal);
    private int _calls;
    private int _entered;

    public int Calls => Volatile.Read(ref _calls);

    /// <summary>Requests that have reached an answer, held ones included.</summary>
    public int Entered => Volatile.Read(ref _entered);

    public static string Url(string path = "client.json") => "https://agent.example/" + path;

    /// <summary>A URL of exactly <paramref name="length"/> characters on agent.example.</summary>
    public static string UrlOfLength(int length)
    {
        const string start = "https://agent.example/";
        return start + new string('a', length - start.Length);
    }

    public static Dictionary<string, object?> DocumentOf(string url, string name = "Test agent", string[]? redirects = null) => new()
    {
        ["client_id"] = url,
        ["client_name"] = name,
        ["redirect_uris"] = redirects ?? [AgentFlows.LoopbackRedirect],
        ["token_endpoint_auth_method"] = "none",
    };

    public void Serve(string url, object? document = null, string? cacheControl = null) =>
        Answer(url, () =>
        {
            var response = Json(JsonSerializer.Serialize(document ?? DocumentOf(url)));
            if (cacheControl is not null)
            {
                response.Headers.TryAddWithoutValidation("Cache-Control", cacheControl);
            }

            return response;
        });

    public void Answer(string url, Func<HttpResponseMessage> answer) => _answers[url] = _ => Task.FromResult(answer());

    /// <summary>Answers <paramref name="url"/> only after <paramref name="gate"/> completes, or never, until the request is cancelled.</summary>
    public void Hold(string url, Task gate, Func<HttpResponseMessage> answer) =>
        _answers[url] = async cancellationToken =>
        {
            await gate.WaitAsync(cancellationToken);
            return answer();
        };

    /// <summary>Like <see cref="Hold"/>, but the held request ignores cancellation, so it keeps its fetch slot until <paramref name="gate"/> completes.
    /// The caller must complete the gate in a <c>finally</c>: the held request ignores the test's own token too.</summary>
    public void HoldIgnoringCancellation(string url, Task gate, Func<HttpResponseMessage> answer) =>
        _answers[url] = async _ =>
        {
            await gate;
            return answer();
        };

    public static HttpResponseMessage Json(string body, string mediaType = "application/json") =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, mediaType) };

    /// <summary>Waits until <paramref name="count"/> requests have entered, for at most 10 seconds.</summary>
    public async Task WaitForEnteredAsync(int count)
    {
        for (var i = 0; i < 1000 && Entered < count; i++)
        {
            await Task.Delay(10);
        }

        Assert.True(Entered >= count, $"Only {Entered} of {count} fetches started.");
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        if (!_answers.TryGetValue(request.RequestUri!.OriginalString, out var answer))
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        Interlocked.Increment(ref _entered);
        return await answer(cancellationToken);
    }

    /// <summary>The client factory disposes its handlers when it rotates them; this one lives as long as the test.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2215", Justification = "The base must not dispose: the client factory rotates handlers, the test owns this one.")]
    protected override void Dispose(bool disposing)
    {
    }
}

/// <summary>
/// A 200 application/json answer whose body is read through <paramref name="read"/>, so a test can cut the connection or drip the bytes.
/// The read gets the token the reader passes, so a reader that passes none cannot be stopped.
/// </summary>
public sealed class ScriptedBodyContent : HttpContent
{
    private readonly Func<int, Memory<byte>, CancellationToken, ValueTask<int>> _read;

    public ScriptedBodyContent(Func<int, Memory<byte>, CancellationToken, ValueTask<int>> read)
    {
        _read = read;
        Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
    }

    public static HttpResponseMessage Response(Func<int, Memory<byte>, CancellationToken, ValueTask<int>> read) =>
        new(HttpStatusCode.OK) { Content = new ScriptedBodyContent(read) };

    protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(new Body(_read));

    protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) => CreateContentReadStreamAsync();

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => throw new NotSupportedException();

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }

    private sealed class Body(Func<int, Memory<byte>, CancellationToken, ValueTask<int>> read) : Stream
    {
        private int _reads;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            read(_reads++, buffer, cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
