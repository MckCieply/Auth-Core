using System.Net;
using System.Net.Http.Json;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → verify step 6: a slot reserved before the lookup is given back when no refusal verdict was produced (a failed lookup, a request cancelled during the lookup).</summary>
public sealed class ApiKeyRefusalRefundTests : ApiKeyTestBase
{
    private readonly FlakyStore _flaky = new();

    public ApiKeyRefusalRefundTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        Factory.WithServices(services => services.AddScoped<IApiKeyStore>(provider => new FlakyApiKeyStore(
            new ApiKeyStore(provider.GetRequiredService<Auth.Infrastructure.Persistence.AuthDbContext>()), _flaky)));
    }

    private sealed class FlakyStore
    {
        public volatile bool Failing = true;
        public volatile bool Hanging;
        public readonly TaskCompletionSource LookupStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class FlakyApiKeyStore(IApiKeyStore inner, FlakyStore state) : IApiKeyStore
    {
        public async Task<StoredKey?> FindAsync(string id, CancellationToken cancellationToken)
        {
            if (state.Hanging)
            {
                state.LookupStarted.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);   // ends only when the request is aborted: no verdict
            }

            return state.Failing ? throw new InvalidOperationException("the database is down") : await inner.FindAsync(id, cancellationToken);
        }
    }

    [Fact]
    public async Task A_failed_lookup_gives_its_slot_back()
    {
        var valid = await CreateKeyAsync(await CreateCompanyAsync());
        for (var i = 0; i < 15; i++)
        {
            var failed = false;
            try
            {
                using var response = await VerifyKeyAsync(ApiKeyFormat.NewKey().Key);
                failed = (int)response.StatusCode >= 500;
                Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
            }
            catch (InvalidOperationException)
            {
                failed = true;   // the test server rethrows what the host did not answer
            }

            Assert.True(failed);
        }

        _flaky.Failing = false;
        using var after = await VerifyKeyAsync(valid.Key);

        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        Assert.True((await JsonAsync(after))["active"]!.GetValue<bool>());
    }
    [Fact]
    public async Task A_request_cancelled_during_the_lookup_gives_its_slot_back()
    {
        _flaky.Failing = false;
        _flaky.Hanging = true;
        using (var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, ApiKeyPaths.Verify);
            request.Headers.Add(AuthAppFactory.RemoteAddressHeader, BackendAddress);
            request.Headers.TryAddWithoutValidation(ApiKeyPaths.VerifierHeader, Factory.VerifierSecret);
            request.Content = JsonContent.Create(new { key = ApiKeyFormat.NewKey().Key, client_ip = EndClient });

            var sending = Client.SendAsync(request, cancel.Token);
            await _flaky.LookupStarted.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending);
        }

        _flaky.Hanging = false;
        await Task.Delay(500, TestContext.Current.CancellationToken);   // the host gives the slot back after the abort reaches the lookup

        // The cancelled request left the end client its whole allowance: 10 refusals, then 429.
        for (var i = 0; i < 10; i++)
        {
            using var refused = await VerifyKeyAsync(ApiKeyFormat.NewKey().Key);
            Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
            Assert.False((await JsonAsync(refused))["active"]!.GetValue<bool>());
        }

        using var limited = await VerifyKeyAsync(ApiKeyFormat.NewKey().Key);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }
}
