using System.Net;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Auth.Server.Tokens;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criteria 12 and 13: the checks before any decision, and the first arrival.</summary>
public sealed class AuthorizeEndpointTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    // Where OpenIddict raises the error itself its code stands (spec 0023): a request or
    // request_uri parameter is request_not_supported / request_uri_not_supported, each before any check of this spec runs.
    public static TheoryData<string, string> Failures => new()
    {
        { "unknown_client", "invalid_client" },
        { "blocked_client", "invalid_client" },
        { "unregistered_redirect", "invalid_redirect_uri" },
        { "near_match_redirect", "invalid_redirect_uri" },
        { "https_redirect_with_port", "invalid_redirect_uri" },
        { "missing_redirect", "invalid_request" },
        { "response_type_token", "unsupported_response_type" },
        { "missing_challenge", "invalid_request" },
        { "plain", "invalid_request" },
        { "challenge_without_method", "invalid_request" },
        { "empty_request_parameter", "invalid_request" },
        { "challenge_of_42", "invalid_request" },
        { "challenge_of_44", "invalid_request" },
        { "missing_resource", "invalid_target" },
        { "unknown_resource", "invalid_target" },
        { "resource_with_slash", "invalid_target" },
        { "two_resources", "invalid_target" },
        { "scope_members_manage", "invalid_scope" },
        { "scope_star", "invalid_scope" },
        { "scope_unknown", "invalid_scope" },
        { "prompt_none", "login_required" },
        { "request_parameter", "request_not_supported" },
        { "request_uri_parameter", "request_uri_not_supported" },
        { "duplicated_state", "invalid_request" },
        { "duplicated_client_id", "invalid_request" },
        { "state_of_513", "invalid_request" },
        { "scope_of_513", "invalid_request" },
        { "query_over_8192", "invalid_request" },
        { "client_id_of_513", "invalid_request" },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Each_failure_before_a_decision_goes_to_the_consent_url(string failure, string error)
    {
        var client = await RegisterAsync();
        var https = await RegisterAsync("https://agent.example/cb", "web");
        var query = Query(client);
        var extra = new List<KeyValuePair<string, string>>();
        switch (failure)
        {
            case "unknown_client": query = query with { ClientId = "aaaaaaaaaaaaaaaaaaaaaaaa" }; break;
            case "blocked_client": await BlockAsync(client); break;
            case "unregistered_redirect": query = query with { RedirectUri = "http://127.0.0.1:33418/other" }; break;
            case "near_match_redirect": query = query with { RedirectUri = "http://127.0.0.1:33418/callback/" }; break;
            case "https_redirect_with_port": query = Query(https, "https://agent.example:8443/cb"); break;
            case "missing_redirect": query = query with { RedirectUri = null }; break;
            case "response_type_token": query = query with { ResponseType = "token" }; break;
            case "missing_challenge": query = query with { CodeChallenge = null, CodeChallengeMethod = null }; break;
            case "plain": query = query with { CodeChallengeMethod = "plain" }; break;
            case "challenge_without_method": query = query with { CodeChallengeMethod = null }; break;
            case "empty_request_parameter": extra.Add(new("request", "")); break;
            case "challenge_of_42": query = query with { CodeChallenge = query.CodeChallenge![..42] }; break;
            case "challenge_of_44": query = query with { CodeChallenge = query.CodeChallenge + "A" }; break;
            case "missing_resource": query = query with { Resource = null }; break;
            case "unknown_resource": query = query with { Resource = "http://localhost:8080/other" }; break;
            case "resource_with_slash": query = query with { Resource = AuthAppFactory.McpResource + "/" }; break;
            case "two_resources": extra.Add(new("resource", AuthAppFactory.McpResource)); break;
            case "scope_members_manage": query = query with { Scope = "members:manage" }; break;
            case "scope_star": query = query with { Scope = "*" }; break;
            case "scope_unknown": query = query with { Scope = "reports:read unknown" }; break;
            case "prompt_none": extra.Add(new("prompt", "none")); break;
            case "request_parameter": extra.Add(new("request", "eyJhbGciOiJub25lIn0.e30.")); break;
            case "request_uri_parameter": extra.Add(new("request_uri", "urn:example:1")); break;
            case "duplicated_state": extra.Add(new("state", "other")); break;
            case "duplicated_client_id": extra.Add(new("client_id", client)); break;
            case "state_of_513": query = query with { State = new string('s', 513) }; break;
            case "scope_of_513": query = query with { Scope = "reports:read" + new string(' ', 501) }; break;
            case "query_over_8192": extra.Add(new("x", new string('x', 8200))); break;
            case "client_id_of_513": query = query with { ClientId = new string('c', 513) }; break;
            default: throw new ArgumentOutOfRangeException(nameof(failure), failure, null);
        }

        using var response = await AuthorizeAsync(query with { Extra = extra });

        Assert.Equal(error, AgentFlows.ConsentErrorOf(response));
        Assert.Empty(Browser.BindingCookies);
    }

    [Fact]
    public async Task An_unknown_metadata_document_client_resolves_before_openiddict_looks_it_up()
    {
        var url = FakeMetadataServer.Url();
        Metadata.Serve(url);

        using var response = await AuthorizeAsync(Query(url));

        Assert.Equal(1, Metadata.Calls);
        Assert.NotNull(await ClientRowAsync(url));
        AgentFlows.HandleOf(response);
    }

    [Fact]
    public async Task A_post_to_authorize_is_invalid_request_and_never_fetches()
    {
        // Review 1, P2-2: the spec's endpoint is GET only. A POST with a metadata URL in the query and the real parameters in the form is
        // refused before any check reads either source, so no document is fetched and no client row is written.
        var url = FakeMetadataServer.Url();
        Metadata.Serve(url);
        var client = await RegisterAsync();
        var form = QueryHelpers.ParseQuery(Query(client).ToString())
            .Select(p => KeyValuePair.Create(p.Key, p.Value.ToString()));
        using var request = new HttpRequestMessage(HttpMethod.Post, McpPaths.Authorize + "?client_id=" + Uri.EscapeDataString(url))
        {
            Content = new FormUrlEncodedContent(form),
        };

        using var response = await Agent.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(response));
        Assert.Equal(0, Metadata.Calls);
        Assert.Null(await ClientRowAsync(url));
        Assert.Equal(0, await InDbAsync(db => db.PendingAgentRequests.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_full_cap_is_temporarily_unavailable_for_a_new_document_client()
    {
        Factory.WithRemoteAddressHeader();
        await SeedClientsAsync("203.0.113.7/32", AgentClientStore.PerPrefixCap);   // batch A: an IPv4 prefix is stored as a /32
        var url = FakeMetadataServer.Url();
        Metadata.Serve(url);
        using var request = new HttpRequestMessage(HttpMethod.Get, McpPaths.Authorize + Query(url));
        request.Headers.Add(AuthAppFactory.RemoteAddressHeader, "203.0.113.7");

        using var response = await Agent.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal("temporarily_unavailable", AgentFlows.ConsentErrorOf(response));
        Assert.Equal(0, Metadata.Calls);
    }

    [Fact]
    public async Task A_host_block_covers_a_client_through_every_redirect_uri_it_registered()
    {
        var (response, body) = await AgentFlows.RegisterAsync(Client, AgentFlows.RegistrationBody(
            redirects: ["https://good.example/cb", "https://blocked.example/cb"], applicationType: "web"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var client = body.GetProperty("client_id").GetString()!;
        await BlockHostAsync("blocked.example");

        using var answer = await AuthorizeAsync(Query(client, "https://good.example/cb"));

        Assert.Equal("invalid_client", AgentFlows.ConsentErrorOf(answer));
    }

    [Fact]
    public async Task A_host_block_covers_a_client_through_its_client_uri()
    {
        var (response, body) = await AgentFlows.RegisterAsync(Client, AgentFlows.RegistrationBody(
            redirects: ["https://good.example/cb"], applicationType: "web", clientUri: "https://blocked.example/about"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var client = body.GetProperty("client_id").GetString()!;
        await BlockHostAsync("blocked.example");

        using var answer = await AuthorizeAsync(Query(client, "https://good.example/cb"));

        Assert.Equal("invalid_client", AgentFlows.ConsentErrorOf(answer));
    }

    [Fact]
    public async Task A_host_block_covers_a_document_client_whose_stored_copy_lists_the_host()
    {
        var url = FakeMetadataServer.Url();
        Metadata.Serve(url, FakeMetadataServer.DocumentOf(url, redirects: ["https://good.example/cb", "https://blocked.example/cb"]));
        Assert.Null(await ResolveAsync(url));
        await BlockHostAsync("blocked.example");

        using var answer = await AuthorizeAsync(Query(url, "https://good.example/cb"));

        Assert.Equal("invalid_client", AgentFlows.ConsentErrorOf(answer));
    }

    [Fact]
    public async Task A_blocked_document_client_with_an_expired_copy_is_not_fetched_again()
    {
        var url = FakeMetadataServer.Url();
        Metadata.Serve(url);
        Assert.Null(await ResolveAsync(url));
        await BlockAsync(url);
        Clock.Advance(TimeSpan.FromDays(2));

        using var answer = await AuthorizeAsync(Query(url));

        Assert.Equal("invalid_client", AgentFlows.ConsentErrorOf(answer));
        Assert.Equal(1, Metadata.Calls);
    }

    [Theory]
    [InlineData(8192, true)]
    [InlineData(8193, false)]
    public async Task The_query_cap_counts_the_question_mark(int length, bool allowed)
    {
        // Spec 0023, authorization endpoint step 1: "the query string at most 8,192 bytes". QueryString.Value includes the leading "?",
        // and the code counts it, so a query of 8,192 characters with its "?" is the longest that passes. RFC 3986 does not count
        // the "?", so this is one stricter than the spec; the deviation is recorded as spec 0023 Amendment A3 and pinned here.
        var client = await RegisterAsync();
        var bare = Query(client) with { Extra = [new("x", "")] };
        var padding = new string('x', length - bare.ToString().Length);

        using var response = await AuthorizeAsync(Query(client) with { Extra = [new("x", padding)] });

        if (allowed)
        {
            AgentFlows.HandleOf(response);
        }
        else
        {
            Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(response));
        }
    }

    [Fact]
    public async Task A_host_block_in_another_case_with_a_trailing_dot_still_covers_the_redirect_uri()
    {
        var client = await RegisterAsync("https://blocked.example/cb", "web");
        await BlockHostAsync("BLOCKED.example.");

        using var answer = await AuthorizeAsync(Query(client, "https://blocked.example/cb"));

        Assert.Equal("invalid_client", AgentFlows.ConsentErrorOf(answer));
    }

    [Fact]
    public async Task In_production_the_binding_cookie_is_secure()
    {
        // Review 12, Minor 2: every other test runs in Development, where the cookie is not Secure. A mutant that always passes
        // development = true survives them.
        // Outside Development the settings must be https, so the host gets an https issuer, resource and consent URL; the client is an
        // operator client because the dynamic register path is off for this host.
        Factory.WithEnvironment("Production")
            .WithSetting(TokenOptions.IssuerKey, "https://app.example.com/auth")
            .WithSetting(McpSettings.ResourcesKey + ":0", "https://app.example.com/mcp")
            .WithSetting(McpSettings.ConsentUrlKey, "https://app.example.com/connect-agent");
        var client = await AddOperatorClientAsync("Production cookie");

        using var response = await AuthorizeAsync(Query(client) with { Resource = "https://app.example.com/mcp" });

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.StartsWith("https://app.example.com/connect-agent?request=", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
        var cookie = Assert.Single(SetCookieHeaderValue.ParseList(response.Headers.GetValues("Set-Cookie").ToList()));
        Assert.True(cookie.Secure);
    }

    private Task<int> BlockHostAsync(string host) => InDbAsync(async db =>
    {
        db.AgentClientHostBlocks.Add(new AgentClientHostBlock { Host = host, BlockedAt = Clock.GetUtcNow() });
        return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    });

    private Task<int> BlockAsync(string clientId) => InDbAsync(async db =>
    {
        var row = await db.AgentClients.SingleAsync(c => c.ClientId == clientId, TestContext.Current.CancellationToken);
        row.BlockedAt = Clock.GetUtcNow();
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return 0;
    });

    [Fact]
    public async Task A_valid_request_answers_302_to_the_consent_url_and_sets_its_own_cookie()
    {
        var client = await RegisterAsync();

        using var response = await AuthorizeAsync(Query(client));

        var handle = AgentFlows.HandleOf(response);
        Assert.Equal(43, handle.Length);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        var cookie = Assert.Single(SetCookieHeaderValue.ParseList(response.Headers.GetValues("Set-Cookie").ToList()));
        Assert.Matches("^auth_ar_[a-z0-9]{8}$", cookie.Name.ToString());
        Assert.Equal("/auth/oauth", cookie.Path.ToString());
        Assert.True(cookie.HttpOnly);
        Assert.Equal(Microsoft.Net.Http.Headers.SameSiteMode.Lax, cookie.SameSite);
        Assert.Equal(TimeSpan.FromMinutes(10), cookie.MaxAge);
        Assert.False(cookie.Secure);   // Development; BindingCookiesTests covers Production
    }

    [Fact]
    public async Task The_stored_row_holds_hashes_only()
    {
        var started = await StartAsync();
        var binding = Browser.Cookies[BindingCookies.NameOf(started.Label)];

        var row = await PendingRowAsync(started.Handle);

        Assert.Equal(AgentSecrets.Hash(started.Handle), row.HandleHash);
        Assert.Equal(AgentSecrets.Hash(binding), row.BindingHash);
        var text = await InDbAsync(db => db.Database.SqlQuery<string>(
                $"""SELECT row_to_json(r)::text AS "Value" FROM "PendingAgentRequests" r""")
            .SingleAsync(TestContext.Current.CancellationToken));
        Assert.DoesNotContain(started.Handle, text, StringComparison.Ordinal);
        Assert.DoesNotContain(binding, text, StringComparison.Ordinal);
        Assert.Equal(Clock.GetUtcNow().AddMinutes(10), row.ExpiresAt, TimeSpan.FromSeconds(1));
        Assert.Null(row.UserId);
        Assert.Null(row.Decision);
    }

    [Fact]
    public async Task Openid_names_are_dropped_and_the_rest_is_requested()
    {
        var client = await RegisterAsync();

        var started = await StartAsync(Query(client) with { Scope = "openid reports:read offline_access" });

        Assert.Equal(["reports:read"], (await PendingRowAsync(started.Handle)).RequestedPermissions);
    }

    [Fact]
    public async Task No_scope_requests_every_product_permission()
    {
        var started = await StartAsync();

        Assert.Equal(["reports:approve", "reports:read", "templates:manage"], (await PendingRowAsync(started.Handle)).RequestedPermissions.Order());
    }

    [Fact]
    public async Task A_resource_in_upper_case_is_stored_as_the_configured_one()
    {
        var client = await RegisterAsync();

        var started = await StartAsync(Query(client) with { Resource = "HTTP://LOCALHOST:8080/mcp" });

        Assert.Equal(AuthAppFactory.McpResource, (await PendingRowAsync(started.Handle)).Resource);
    }

    [Fact]
    public async Task Two_requests_in_one_browser_get_two_cookies()
    {
        var first = await StartAsync();
        var second = await StartAsync();

        Assert.NotEqual(first.Label, second.Label);
        Assert.Equal(2, Browser.BindingCookies.Count());
    }

    [Fact]
    public async Task The_client_is_marked_used_at_most_once_a_minute()
    {
        var started = await StartAsync();
        var first = (await ClientRowAsync(started.ClientId))!.LastUsedAt;
        Assert.Equal(Clock.GetUtcNow(), first!.Value, TimeSpan.FromSeconds(1));

        Clock.Advance(TimeSpan.FromSeconds(30));
        await StartAsync(Query(started.ClientId));
        Assert.Equal(first, (await ClientRowAsync(started.ClientId))!.LastUsedAt);

        Clock.Advance(TimeSpan.FromSeconds(31));
        await StartAsync(Query(started.ClientId));
        Assert.Equal(Clock.GetUtcNow(), (await ClientRowAsync(started.ClientId))!.LastUsedAt!.Value, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task An_approval_parameter_never_creates_a_request()
    {
        var client = await RegisterAsync();

        using var response = await AuthorizeAsync(Query(client) with { Extra = [new("approval", AgentSecrets.New())] });

        Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(response));
        Assert.Equal(0, await InDbAsync(db => db.PendingAgentRequests.CountAsync(TestContext.Current.CancellationToken)));
    }
}
