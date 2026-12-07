using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Api;
using Auth.Server.Tenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0022, B1, criterion 8: one case per HTTP writer. The body is the 0.6.0 members in their order, then <c>docs_url</c> with the address
/// of the code's section of the error page; the status and the headers are the ones 0.6.0 gave.
/// </summary>
public sealed class ErrorBodyTests(PostgresFixture postgres, KeyMaterialFixture keys) : ApiKeyTestBase(postgres, keys)
{
    private const string NewPassword = "Brand-New-Passw0rd";

    /// <summary>
    /// Criterion 8: the status, the 0.6.0 members with their values in their order, then docs_url last.
    /// </summary>
    internal static async Task AssertBodyAsync(HttpResponseMessage response, int status, string code, params (string Name, JsonNode? Value)[] others)
    {
        ArgumentNullException.ThrowIfNull(response);
        var raw = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True((int)response.StatusCode == status, $"Expected {status}, got {(int)response.StatusCode}: {raw}");
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = JsonNode.Parse(raw)!.AsObject();

        var expected = others.Select(o => o.Name).Prepend("error").Append("docs_url").ToList();
        Assert.Equal(expected, body.Select(p => p.Key).ToList());
        Assert.Equal(code, (string?)body["error"]);
        foreach (var (name, value) in others)
        {
            Assert.True(JsonNode.DeepEquals(value, body[name]), $"{name}: expected {value?.ToJsonString()}, got {body[name]?.ToJsonString()}");
        }

        Assert.Equal(ErrorCatalog.DocsUrl(code), (string?)body["docs_url"]);
    }

    private static void AssertNoStore(HttpResponseMessage response) => Assert.True(response.Headers.CacheControl?.NoStore, "Cache-Control: no-store expected");

    private async Task<string> ResetTokenAsync()
    {
        using var forgot = await AccountApi.Forgot(Client, Factory.SeedEmail);
        Assert.Equal(HttpStatusCode.Accepted, forgot.StatusCode);
        await DispatchAsync();
        return TokenIn(Mail.Sent[^1]);
    }

    /// <summary>The middleware in the order Program.cs gives it, with a final step that throws.</summary>
    private static async Task<HttpResponseMessage> ThrowingPipelineAsync(string path, Exception thrown)
    {
        using var host = await new HostBuilder()
            .ConfigureWebHost(web => web
                .UseTestServer()
                .Configure(app =>
                {
                    app.UseErrorHandling();
                    app.Run(_ => throw thrown);
                }))
            .StartAsync(TestContext.Current.CancellationToken);
        var response = await host.GetTestClient().PostAsync(path, new StringContent("{}"), TestContext.Current.CancellationToken);
        await response.Content.LoadIntoBufferAsync();
        return response;
    }

    [Fact]
    public async Task ApiResults_Error_writes_docs_url()
    {
        var (_, _, token) = await CompanyWithAdminAsync();

        using var response = await TenancyApi.Send(Client, HttpMethod.Delete, $"/auth/org/members/{Guid.NewGuid()}", token);

        await AssertBodyAsync(response, 404, "not_found");
        AssertNoStore(response);
    }

    [Fact]
    public async Task ApiResults_Refused_with_a_limit_writes_retry_after_and_docs_url()
    {
        var http = new DefaultHttpContext { RequestServices = new ServiceCollection().AddOptions().AddLogging().BuildServiceProvider() };
        http.Response.Body = new MemoryStream();

        await ApiResults.Refused(Outcome.Limited(TimeSpan.FromSeconds(42))).ExecuteAsync(http);

        http.Response.Body.Position = 0;
        var body = JsonNode.Parse(await new StreamReader(http.Response.Body).ReadToEndAsync())!.AsObject();
        Assert.Equal(429, http.Response.StatusCode);
        Assert.Equal(["error", "retry_after_seconds", "docs_url"], body.Select(p => p.Key).ToList());
        Assert.Equal("too_many_attempts", (string?)body["error"]);
        Assert.Equal("42", http.Response.Headers.RetryAfter.ToString());
        Assert.Equal("no-store", http.Response.Headers.CacheControl.ToString());
        Assert.Equal("no-cache", http.Response.Headers.Pragma.ToString());
        Assert.Equal(42, (int?)body["retry_after_seconds"]);
        Assert.Equal(ErrorCatalog.DocsUrl("too_many_attempts"), (string?)body["docs_url"]);
    }

    [Fact]
    public async Task TooManyAttempts_of_the_login_lockout_keeps_retry_after_and_writes_docs_url()
    {
        await LockoutApi.FailAsync(Client, Clock, Factory.SeedEmail, 10);

        using var refused = await LoginApi.Login(Client, Factory.SeedEmail, Factory.SeedPassword);

        var seconds = (int)refused.Headers.RetryAfter!.Delta!.Value.TotalSeconds;
        await AssertBodyAsync(refused, 429, "too_many_attempts", ("retry_after_seconds", seconds));
        AssertNoStore(refused);
    }

    [Fact]
    public async Task AccountResults_weak_password_keeps_its_rules()
    {
        var token = await ResetTokenAsync();

        using var weak = await AccountApi.Reset(Client, token, "abc");

        await AssertBodyAsync(weak, 400, "weak_password", ("rules", new JsonArray("too_short", "requires_upper", "requires_digit")));
        AssertNoStore(weak);
    }

    [Fact]
    public async Task AccountResults_invalid_token()
    {
        using var response = await AccountApi.Reset(Client, "not-a-token", NewPassword);

        await AssertBodyAsync(response, 400, "invalid_token");
        AssertNoStore(response);
    }

    [Fact]
    public async Task AccountResults_no_membership()
    {
        await CreateUserAsync("lonely@example.com", confirmed: true, member: false);

        using var response = await LoginApi.Login(Client, "lonely@example.com", UserPassword);

        await AssertBodyAsync(response, 403, "no_membership");
        AssertNoStore(response);
    }

    [Fact]
    public async Task AccountResults_email_not_verified()
    {
        await CreateUserAsync("both@example.com", confirmed: false, member: false);

        using var response = await LoginApi.Login(Client, "both@example.com", UserPassword);

        await AssertBodyAsync(response, 403, "email_not_verified");
        AssertNoStore(response);
    }

    [Fact]
    public async Task Middleware_internal_error()
    {
        using var response = await ThrowingPipelineAsync("/auth/me", new InvalidOperationException("boom"));

        await AssertBodyAsync(response, 500, "internal_error");
        AssertNoStore(response);
    }

    [Fact]
    public async Task Middleware_temporarily_unavailable()
    {
        using var response = await ThrowingPipelineAsync("/auth/refresh", new TimeoutException("db is out"));

        await AssertBodyAsync(response, 503, "temporarily_unavailable");
        Assert.Equal(TimeSpan.FromSeconds(5), response.Headers.RetryAfter?.Delta);
        AssertNoStore(response);
    }

    [Theory]
    [InlineData(StatusCodes.Status413PayloadTooLarge)]
    [InlineData(StatusCodes.Status400BadRequest)]
    public async Task Middleware_invalid_request_for_a_body_over_the_limit(int status)
    {
        using var response = await ThrowingPipelineAsync("/auth/login", new BadHttpRequestException("rejected-by-the-server", status));

        await AssertBodyAsync(response, status, "invalid_request");
        AssertNoStore(response);
    }

    [Fact]
    public async Task TooManyRequests_keeps_retry_after()
    {
        var key = await CreateKeyAsync(await CreateCompanyAsync());
        for (var i = 0; i < 10; i++)
        {
            using var wrong = await VerifyAsync(new { key = key.Key }, ["wrong"]);
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }

        using var limited = await VerifyAsync(new { key = key.Key }, ["wrong"]);

        var seconds = (int)limited.Headers.RetryAfter!.Delta!.Value.TotalSeconds;
        await AssertBodyAsync(limited, 429, "too_many_requests", ("retry_after_seconds", seconds));
        AssertNoStore(limited);
    }

    [Fact]
    public async Task Login_invalid_credentials()
    {
        using var response = await LoginApi.Login(Client, Factory.SeedEmail, "definitely-wrong");

        await AssertBodyAsync(response, 401, "invalid_credentials");
        AssertNoStore(response);
    }

    [Fact]
    public async Task JsonCharsetGuard_unsupported_media_type()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/auth/login") { Content = new StringContent("{}", Encoding.UTF8) };
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json; charset=utf-16");

        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);

        await AssertBodyAsync(response, 415, "unsupported_media_type");
    }

    [Fact]
    public async Task ApiKeyEndpoints_invalid_verifier()
    {
        using var response = await VerifyAsync("not json at all", ["wrong"]);

        await AssertBodyAsync(response, 401, "invalid_verifier");
        AssertNoStore(response);
    }
}

/// <summary>The verification endpoint with a secret that is too short (spec 0020, criterion 2): a host the first class cannot be.</summary>
public sealed class ErrorBodyKeyTests(PostgresFixture postgres, KeyMaterialFixture keys) : ApiKeyTestBase(postgres, keys, verifierSecret: "too-short")
{
    [Fact]
    public async Task ApiKeyEndpoints_api_keys_unavailable()
    {
        using var response = await VerifyAsync(new { key = "x" }, ["too-short"]);

        await ErrorBodyTests.AssertBodyAsync(response, 503, "api_keys_unavailable");
        Assert.True(response.Headers.CacheControl?.NoStore, "Cache-Control: no-store expected");
    }
}
