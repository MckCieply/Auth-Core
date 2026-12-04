using System.Data.Common;
using System.Net;
using System.Text.RegularExpressions;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0020 → What a key reaches (criterion 17): every endpoint of Auth-Core that requires authorization, taken from the endpoint data
/// source so that a future endpoint is covered too, answers a valid key with the <c>401</c> of a malformed token and reads no key.
/// </summary>
public sealed partial class ApiKeyReachTests : ApiKeyTestBase
{
    private const string Placeholder = "0193a6f0-0000-7000-8000-000000000017";

    private readonly ApiKeysTableWatch _watch = new();

    public ApiKeyReachTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        Factory.WithServices(services => services.ConfigureDbContext<AuthDbContext>(options => options.AddInterceptors(_watch)));
    }

    [GeneratedRegex("\\{[^}]+\\}")]
    private static partial Regex RouteParameter();

    [Fact]
    public async Task Every_endpoint_that_requires_authorization_refuses_a_key_as_a_malformed_token_and_reads_no_key()
    {
        var key = await CreateKeyAsync(await CreateCompanyAsync());
        _watch.Reset();

        var calls = Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => (e.Metadata.GetMetadata<IAuthorizeData>() is not null || e.Metadata.GetMetadata<AuthorizationPolicy>() is not null)
                && e.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                .Where(m => m != "HEAD")
                .Select(m => (Method: m, Path: RouteParameter().Replace(e.RoutePattern.RawText!, Placeholder))))
            .ToList();

        Assert.True(calls.Count >= 20, $"Only {calls.Count} endpoints require authorization: the enumeration is broken.");
        foreach (var (method, path) in calls)
        {
            using var withKey = await CallWithBearerAsync(method, path, key.Key);
            using var malformed = await CallWithBearerAsync(method, path, "not-a-token");

            Assert.True(withKey.StatusCode == HttpStatusCode.Unauthorized, $"{method} {path} answered {(int)withKey.StatusCode} to a key.");
            Assert.Equal(await Fingerprint(malformed), await Fingerprint(withKey));
        }

        Assert.Equal(0, Lookups.Count);
        Assert.Equal(0, _watch.Count);
    }

    private async Task<HttpResponseMessage> CallWithBearerAsync(string method, string path, string bearer)
    {
        using var request = RateLimitApi.Request(new HttpMethod(method), path, EndClient);
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + bearer);
        return await Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>Counts the statements of the host's contexts that name the <c>ApiKeys</c> table.</summary>
    private sealed class ApiKeysTableWatch : DbCommandInterceptor
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void Reset() => Interlocked.Exchange(ref _count, 0);

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Observe(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Observe(command);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            Observe(command);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Observe(command);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
        {
            Observe(command);
            return result;
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            Observe(command);
            return ValueTask.FromResult(result);
        }

        private void Observe(DbCommand command)
        {
            if (command.CommandText.Contains("\"ApiKeys\"", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _count);
            }
        }
    }
}
