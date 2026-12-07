using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Account;
using Auth.Server.Api;
using Auth.Server.Providers;
using Auth.Server.Sessions;
using Auth.Server.Signup;
using Auth.Server.Tenancy;
using Auth.Server.Tokens;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenIddict.Abstractions;
using OpenIddict.Server;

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

    // Token paths, spec 0022 criterion 8. 0.6.0 reference, observed before the change (OpenIddict's writer, indented):
    // 400 {"error":"invalid_request","error_description":"..."} on the login, the refresh GET and the switch GET; the refresh and the switch
    // without a cookie answered exactly {"error":"invalid_grant"}.
    private static (string, JsonNode?) Description(string text) => ("error_description", JsonValue.Create(text));

    [Fact]
    public async Task Login_without_a_password_is_invalid_request()
    {
        using var response = await Client.PostAsync("/auth/login", new StringContent("""{"email":"a@example.com"}""", Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

        await AssertBodyAsync(response, 400, "invalid_request", Description("The request body must be a JSON object with non-empty string properties 'email' and 'password'."));
    }

    [Fact]
    public async Task Login_with_a_form_body_is_invalid_request()
    {
        using var response = await Client.PostAsync("/auth/login", new FormUrlEncodedContent([new("grant_type", "client_credentials")]), TestContext.Current.CancellationToken);

        await AssertBodyAsync(response, 400, "invalid_request", Description("The request body must be 'application/json'."));
    }

    [Fact]
    public async Task Login_with_an_unknown_client_id()
    {
        using var response = await Client.PostAsync(
            "/auth/login", new StringContent("""{"email":"a@example.com","password":"x","client_id":"nobody"}""", Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

        await AssertBodyAsync(response, 401, "invalid_credentials");
    }

    [Fact]
    public async Task Refresh_without_a_cookie_is_invalid_grant()
    {
        using var response = await SessionApi.Refresh(Client, null);

        Assert.Equal(401, (int)response.StatusCode);
        Assert.Equal(ErrorJson.Of("invalid_grant"), await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Refresh_with_a_get_is_invalid_request()
    {
        using var response = await Client.GetAsync("/auth/refresh", TestContext.Current.CancellationToken);

        await AssertBodyAsync(response, 400, "invalid_request", Description("The refresh endpoint only accepts POST requests."));
    }

    [Fact]
    public async Task Switch_without_a_cookie_is_invalid_grant()
    {
        using var response = await SessionApi.Switch(Client, null, """{"org_id":"00000000-0000-0000-0000-000000000001"}""");

        Assert.Equal(401, (int)response.StatusCode);
        Assert.Equal(ErrorJson.Of("invalid_grant"), await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Switch_with_a_get_is_invalid_request()
    {
        using var response = await Client.GetAsync("/auth/switch", TestContext.Current.CancellationToken);

        await AssertBodyAsync(response, 400, "invalid_request", Description("The switch endpoint only accepts POST requests."));
    }

    // Observed on 0.6.0 (HTTP writers, changed in Task 4): signup completion 403 signup_disabled, exchange 400 invalid_request,
    // link 400 invalid_request, finish 403 signup_disabled. Unlink and password answer an empty 401 without a session (no body).
    private async Task AssertTokenPathAnswerAsync(string path, int status, string code)
    {
        using var response = await Client.PostAsync(path, new StringContent("{}", Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

        await AssertBodyAsync(response, status, code);
    }

    [Fact]
    public Task Signup_complete_without_a_ticket() => AssertTokenPathAnswerAsync(SignupCompleteEndpoint.Path, 403, "signup_disabled");

    [Fact]
    public Task Provider_exchange_without_a_ticket() => AssertTokenPathAnswerAsync(ProviderPaths.Exchange, 400, "invalid_request");

    [Fact]
    public Task Provider_link_without_a_ticket() => AssertTokenPathAnswerAsync(ProviderPaths.Link, 400, "invalid_request");

    [Fact]
    public Task Provider_finish_without_a_ticket() => AssertTokenPathAnswerAsync(ProviderPaths.Finish, 403, "signup_disabled");

    [Theory]
    [InlineData(SettingsRequestHandler.UnlinkPath)]
    [InlineData(SettingsRequestHandler.PasswordPath)]
    public async Task Settings_token_paths_without_a_session_are_an_empty_401(string path)
    {
        using var response = await Client.PostAsync(path, new StringContent("{}", Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

        Assert.Equal(401, (int)response.StatusCode);
        Assert.Equal("", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }
}

/// <summary>
/// The OpenIddict handler driven directly, because an error of OpenIddict on the unlink, password, link, finish, exchange and completion paths
/// cannot be provoked from outside (their endpoints write their own answers).
/// </summary>
public sealed class DocsUrlResponseHandlerTests
{
    private static async Task<OpenIddictResponse> RunAsync(string path, OpenIddictResponse response)
    {
        var http = new DefaultHttpContext();
        http.Request.Path = path;
        var transaction = new OpenIddictServerTransaction();
        transaction.Properties[typeof(HttpRequest).FullName!] = new WeakReference<HttpRequest>(http.Request);
        var context = new OpenIddictServerEvents.ApplyTokenResponseContext(transaction) { Response = response };

        await new DocsUrlResponseHandler().HandleAsync(context);
        return context.Response;
    }

    public static TheoryData<string> NinePaths() =>
        [
            "/auth/login", "/auth/refresh", SessionPaths.Switch, SignupCompleteEndpoint.Path,
            ProviderPaths.Exchange, ProviderPaths.Link, ProviderPaths.Finish,
            SettingsRequestHandler.UnlinkPath, SettingsRequestHandler.PasswordPath,
        ];

    [Theory]
    [MemberData(nameof(NinePaths))]
    public async Task An_error_on_a_documented_path_gets_docs_url_and_nothing_else_changes(string path)
    {
        var response = await RunAsync(path, new OpenIddictResponse { Error = "invalid_request", ErrorDescription = "d" });

        Assert.Equal(ErrorCatalog.DocsUrl("invalid_request"), (string?)response["docs_url"]);
        Assert.Equal("invalid_request", response.Error);
        Assert.Equal("d", response.ErrorDescription);
        Assert.Equal(3, response.GetParameters().ToArray().Length);
    }

    [Theory]
    [MemberData(nameof(NinePaths))]
    public async Task A_success_on_a_documented_path_is_untouched(string path)
    {
        var response = await RunAsync(path, new OpenIddictResponse { AccessToken = "t" });

        Assert.Null((string?)response["docs_url"]);
        Assert.Single(response.GetParameters());
    }

    [Theory]
    [InlineData("server_error")]
    [InlineData("invalid_client")]
    [InlineData("unsupported_grant_type")]
    [InlineData("made_up")]
    public async Task A_code_outside_the_catalog_gets_no_field(string code)
    {
        var response = await RunAsync("/auth/login", new OpenIddictResponse { Error = code });

        Assert.Null((string?)response["docs_url"]);
    }

    [Theory]
    [InlineData("/connect/token")]
    [InlineData("/auth/loginx")]
    [InlineData("/auth/me")]
    public async Task Another_path_keeps_the_answer_of_openiddict(string path)
    {
        var response = await RunAsync(path, new OpenIddictResponse { Error = "invalid_request" });

        Assert.Null((string?)response["docs_url"]);
    }

    [Theory]
    [InlineData("/AUTH/Login/")]
    [InlineData("/auth/switch/")]
    public void The_path_check_matches_the_way_openiddict_matches_a_token_endpoint(string path) =>
        Assert.True(DocsUrlResponseHandler.IsDocumentedTokenPath(path));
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
