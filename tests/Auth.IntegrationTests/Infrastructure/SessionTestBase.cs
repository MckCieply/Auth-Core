using Microsoft.Extensions.Time.Testing;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>
/// Base of the session tests (refresh, logout): a host with a controllable clock and a client that carries the
/// refresh cookie by hand (see <see cref="SessionApi"/>).
/// </summary>
public abstract class SessionTestBase : IAsyncLifetime
{
    protected SessionTestBase(PostgresFixture postgres, KeyMaterialFixture keys)
    {
        Postgres = postgres;
        Keys = keys;
        // Starts at the real time and only ever moves forward, so tokens stay valid for system-clock validators.
        Clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        Factory = new AuthAppFactory(postgres, keys).WithClock(Clock);
        _client = new Lazy<HttpClient>(() => SessionApi.CreateClient(Factory), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    protected PostgresFixture Postgres { get; }

    protected KeyMaterialFixture Keys { get; }

    protected FakeTimeProvider Clock { get; }

    protected AuthAppFactory Factory { get; }

    private readonly Lazy<HttpClient> _client;

    /// <summary>
    /// Made at first use, so a test may configure <see cref="Factory"/> in its body before its first request. Thread-safe: parallel tasks
    /// of one test that reach it first together build one host, not several.
    /// </summary>
    protected HttpClient Client => _client.Value;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public virtual async ValueTask DisposeAsync()
    {
        if (_client.IsValueCreated)
        {
            _client.Value.Dispose();
        }

        await Factory.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
