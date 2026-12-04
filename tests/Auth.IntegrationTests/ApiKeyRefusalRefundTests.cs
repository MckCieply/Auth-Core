using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → verify step 6: a slot reserved before the lookup is given back when no refusal verdict was produced (a failed lookup).</summary>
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
    }

    private sealed class FlakyApiKeyStore(IApiKeyStore inner, FlakyStore state) : IApiKeyStore
    {
        public Task<StoredKey?> FindAsync(string id, CancellationToken cancellationToken) =>
            state.Failing ? throw new InvalidOperationException("the database is down") : inner.FindAsync(id, cancellationToken);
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
}
