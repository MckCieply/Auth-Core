using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 14: the approval API. The tests that need an agent token are added by Task 15.</summary>
public sealed class AgentConsentApiTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task Get_shows_the_request_and_every_membership()
    {
        var (company, _, session) = await PersonAsync();
        var started = await StartAsync();

        using var response = await GetRequestAsync(session, started);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var client = body.GetProperty("client");
        Assert.Equal(started.ClientId, client.GetProperty("id").GetString());
        Assert.Equal("dynamic", client.GetProperty("method").GetString());
        Assert.Equal(JsonValueKind.Null, client.GetProperty("verified_host").ValueKind);
        Assert.Equal("127.0.0.1", client.GetProperty("redirect_host").GetString());
        Assert.True(client.GetProperty("local").GetBoolean());
        Assert.Equal(AuthAppFactory.McpResource, body.GetProperty("resource").GetString());
        var companies = body.GetProperty("companies").EnumerateArray().ToList();
        var current = Assert.Single(companies, c => c.GetProperty("current").GetBoolean());
        Assert.Equal(company.ToString(), current.GetProperty("org_id").GetString());
        Assert.Equal("organization", current.GetProperty("kind").GetString());
        Assert.Contains(companies, c => c.GetProperty("kind").GetString() == "personal");
        Assert.Equal(started.Query.Scope is null ? 3 : 1, current.GetProperty("holds").GetArrayLength());
        Assert.Equal(Clock.GetUtcNow().AddMinutes(10), body.GetProperty("expires_at").GetDateTimeOffset(), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task A_metadata_document_client_shows_its_verified_host()
    {
        var (_, _, session) = await PersonAsync();
        var url = FakeMetadataServer.Url();
        Metadata.Serve(url);
        var started = await StartAsync(Query(url));

        using var response = await GetRequestAsync(session, started);

        var client = (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("client");
        Assert.Equal("metadata_document", client.GetProperty("method").GetString());
        Assert.Equal("agent.example", client.GetProperty("verified_host").GetString());
    }

    [Fact]
    public async Task No_token_is_401()
    {
        var started = await StartAsync();

        using var response = await ConsentAsync(HttpMethod.Get, RequestPath(started.Handle), null, started);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task An_unknown_handle_is_404()
    {
        var (_, _, session) = await PersonAsync();
        var started = await StartAsync();

        using var response = await ConsentAsync(HttpMethod.Get, RequestPath(AgentSecrets.New()), session, started);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.NotFound, "not_found");
    }

    [Fact]
    public async Task An_expired_request_is_404()
    {
        var (_, _, session) = await PersonAsync();
        var started = await StartAsync();
        Clock.Advance(TimeSpan.FromMinutes(11));
        session = await SessionApi.LoginAsync(Client, "person@acme.test", UserPassword);   // the 10-minute access token has run out too

        using var response = await GetRequestAsync(session, started);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.NotFound, "not_found");
    }

    [Fact]
    public async Task A_decided_request_is_404_to_every_call()
    {
        var (company, _, session) = await PersonAsync();
        var started = await StartAsync();
        using var denied = await DenyAsync(session, started);
        Assert.Equal(HttpStatusCode.OK, denied.StatusCode);

        using var get = await GetRequestAsync(session, started);
        using var approve = await ApproveAsync(session, started, company);
        using var deny = await DenyAsync(session, started);

        await TenancyApi.AssertErrorAsync(get, HttpStatusCode.NotFound, "not_found");
        await TenancyApi.AssertErrorAsync(approve, HttpStatusCode.NotFound, "not_found");
        await TenancyApi.AssertErrorAsync(deny, HttpStatusCode.NotFound, "not_found");
    }

    [Fact]
    public async Task Without_the_cookie_the_request_is_not_yours()
    {
        var (_, _, session) = await PersonAsync();
        var started = await StartAsync();
        Browser.Remove(BindingCookies.NameOf(started.Label));

        using var response = await GetRequestAsync(session, started);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, "request_not_yours");
    }

    [Fact]
    public async Task With_another_requests_cookie_the_request_is_not_yours()
    {
        var (_, _, session) = await PersonAsync();
        var first = await StartAsync();
        var second = await StartAsync(Query(first.ClientId));

        using var response = await ConsentAsync(HttpMethod.Get, RequestPath(first.Handle), session, first, label: second.Label);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, "request_not_yours");
    }

    [Fact]
    public async Task A_cookie_value_sent_under_another_requests_name_is_not_yours()
    {
        // The value of the first request's cookie, presented under the second request's cookie name: only the cookie named for the
        // request counts, so a value found under any other auth_ar_* name does not bind a browser to it.
        var (_, _, session) = await PersonAsync();
        var first = await StartAsync();
        var second = await StartAsync(Query(first.ClientId));
        using var request = new HttpRequestMessage(HttpMethod.Get, RequestPath(first.Handle));
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", session.AccessToken);
        request.Headers.TryAddWithoutValidation(
            "Cookie",
            $"{SessionApi.CookieName}={session.RefreshToken}; {BindingCookies.NameOf(second.Label)}={Browser.Cookies[BindingCookies.NameOf(first.Label)]}");

        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, "request_not_yours");
    }

    [Fact]
    public async Task A_second_account_after_the_first_get_is_not_yours()
    {
        var (company, _, first) = await PersonAsync("first@acme.test");
        var (_, _, second) = await PersonAsync("second@acme.test");
        var started = await StartAsync();
        using var get = await GetRequestAsync(first, started);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);

        using var otherGet = await GetRequestAsync(second, started);
        using var otherApprove = await ApproveAsync(second, started, company);

        await TenancyApi.AssertErrorAsync(otherGet, HttpStatusCode.Forbidden, "request_not_yours");
        await TenancyApi.AssertErrorAsync(otherApprove, HttpStatusCode.Forbidden, "request_not_yours");
    }

    [Fact]
    public async Task Approve_binds_an_unbound_request_to_the_caller()
    {
        var (company, userId, session) = await PersonAsync("first@acme.test");
        var (_, _, second) = await PersonAsync("second@acme.test");
        var started = await StartAsync();

        using var approved = await ApproveAsync(session, started, company);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal(userId, (await PendingRowAsync(started.Handle)).UserId);

        using var otherDeny = await DenyAsync(second, started);
        Assert.Equal(HttpStatusCode.NotFound, otherDeny.StatusCode);   // decided: not_found comes first
    }

    [Fact]
    public async Task Approve_without_a_device_session_is_session_required()
    {
        var (company, _, session) = await PersonAsync();
        var started = await StartAsync();

        using var response = await ApproveAsync(session with { RefreshToken = "not-a-session" }, started, company);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Unauthorized, "session_required");
    }

    [Fact]
    public async Task Approve_after_the_window_is_confirmation_required_and_deny_is_not()
    {
        var (company, _, session) = await PersonAsync();
        var started = await StartAsync();
        Clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));

        using var approve = await ApproveAsync(session, started, company);
        await TenancyApi.AssertErrorAsync(approve, HttpStatusCode.Forbidden, "confirmation_required");

        using var deny = await DenyAsync(session, started);
        Assert.Equal(HttpStatusCode.OK, deny.StatusCode);
    }

    [Fact]
    public async Task Approve_in_a_company_the_person_is_not_in_is_no_membership()
    {
        var (_, _, session) = await PersonAsync("first@acme.test");
        var (other, _, _) = await PersonAsync("second@acme.test");
        var started = await StartAsync();

        using var response = await ApproveAsync(session, started, other);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, "no_membership");
    }

    [Fact]
    public async Task A_membership_removed_just_before_the_lock_is_no_membership()
    {
        var (company, userId, session) = await PersonAsync();
        var started = await StartAsync();
        var (db, transaction) = await HoldCompanyLockAsync(company);

        var approving = ApproveAsync(session, started, company);
        await WaitForLockWaitAsync(approving);
        await db.Memberships.Where(m => m.CompanyId == company && m.UserId == userId).ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        await transaction.CommitAsync(TestContext.Current.CancellationToken);
        await transaction.DisposeAsync();

        using var response = await approving;
        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, "no_membership");
        Assert.Null((await PendingRowAsync(started.Handle)).Decision);
    }

    [Fact]
    public async Task A_confirmation_window_that_ends_while_approve_waits_for_the_lock_is_confirmation_required()
    {
        // The window is read before the lock and again under it: a wait for the lock can outlast the window.
        var (company, _, session) = await PersonAsync();
        var started = await StartAsync();
        var (_, transaction) = await HoldCompanyLockAsync(company);

        var approving = ApproveAsync(session, started, company);
        await WaitForLockWaitAsync(approving);
        Clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        await transaction.CommitAsync(TestContext.Current.CancellationToken);
        await transaction.DisposeAsync();

        using var response = await approving;
        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, "confirmation_required");
        Assert.Null((await PendingRowAsync(started.Handle)).Decision);
    }

    [Fact]
    public async Task A_session_ended_while_approve_waits_for_the_lock_is_session_required()
    {
        var (company, userId, session) = await PersonAsync();
        var started = await StartAsync();
        var (db, transaction) = await HoldCompanyLockAsync(company);

        var approving = ApproveAsync(session, started, company);
        await WaitForLockWaitAsync(approving);
        var subject = userId.ToString();
        await db.Database.ExecuteSqlAsync($"""UPDATE "OpenIddictAuthorizations" SET "Status" = 'revoked' WHERE "Subject" = {subject}""", TestContext.Current.CancellationToken);
        await transaction.CommitAsync(TestContext.Current.CancellationToken);
        await transaction.DisposeAsync();

        using var response = await approving;
        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Unauthorized, "session_required");
        Assert.Null((await PendingRowAsync(started.Handle)).Decision);
    }

    [Fact]
    public async Task A_request_denied_while_approve_waits_for_the_lock_stays_denied()
    {
        // One decision per request: approve found the request undecided, then the lock held it; deny decides first, and approve's own
        // conditional update must find nothing left to decide.
        var (company, _, session) = await PersonAsync();
        var started = await StartAsync();
        var (_, transaction) = await HoldCompanyLockAsync(company);

        var approving = ApproveAsync(session, started, company);
        await WaitForLockWaitAsync(approving);
        using var denied = await DenyAsync(session, started);
        await transaction.CommitAsync(TestContext.Current.CancellationToken);
        await transaction.DisposeAsync();

        Assert.Equal(HttpStatusCode.OK, denied.StatusCode);
        using var response = await approving;
        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.NotFound, "not_found");
        var row = await PendingRowAsync(started.Handle);
        Assert.Equal("denied", row.Decision);
        Assert.Null(row.CompanyId);
        Assert.Null(row.ApprovedPermissions);
    }

    private static readonly string[] NoPermissions = [];
    private static readonly string[] RepeatedPermission = ["reports:read", "reports:read"];
    private static readonly string[] UnrequestedPermission = ["templates:manage"];
    private static readonly string[] EveryPermission = ["*"];
    private static readonly string[] ReportsRead = ["reports:read"];

    public static TheoryData<string[]> BadPermissions => new()
    {
        NoPermissions,
        RepeatedPermission,
        UnrequestedPermission,
        EveryPermission,
    };

    [Theory]
    [MemberData(nameof(BadPermissions))]
    public async Task Permissions_that_are_empty_repeated_or_not_requested_are_invalid(string[] permissions)
    {
        var (company, _, session) = await PersonAsync();
        var started = await StartAsync(Query(await RegisterAsync()) with { Scope = "reports:read" });

        using var response = await ConsentAsync(HttpMethod.Post, RequestPath(started.Handle) + "/approve", session, started,
            new { org_id = company.ToString(), permissions });

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.BadRequest, "invalid_permissions");
    }

    [Fact]
    public async Task A_chunked_body_past_8_KiB_is_invalid_request_and_a_small_one_is_read()
    {
        // The content has no length (JsonContent buffers and does have one), so the client sends it chunked: ContentLength is null on the
        // server and only the counted read limits it.
        var (company, _, session) = await PersonAsync();
        var large = await StartAsync();
        var small = await StartAsync();

        using var refused = await ConsentAsync(HttpMethod.Post, RequestPath(large.Handle) + "/approve", session, large,
            content: Chunked(company, 9000));
        using var read = await ConsentAsync(HttpMethod.Post, RequestPath(small.Handle) + "/approve", session, small,
            content: Chunked(company, 7000));

        await TenancyApi.AssertErrorAsync(refused, HttpStatusCode.BadRequest, "invalid_request");
        Assert.Null((await PendingRowAsync(large.Handle)).Decision);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    private static UnsizedJsonContent Chunked(Guid company, int padding) =>
        new(JsonSerializer.SerializeToUtf8Bytes(new { org_id = company.ToString(), permissions = ReportsRead, padding = new string('x', padding) }));

    /// <summary>A JSON body of unknown length, which HttpClient sends with <c>Transfer-Encoding: chunked</c>.</summary>
    private sealed class UnsizedJsonContent : HttpContent
    {
        private readonly byte[] _bytes;

        public UnsizedJsonContent(byte[] bytes)
        {
            _bytes = bytes;
            Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(_bytes).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    [Fact]
    public async Task A_permission_the_person_does_not_hold_is_permission_not_held()
    {
        var (company, _, session) = await PersonAsync("member@acme.test", "reports:read");
        var started = await StartAsync();

        using var response = await ApproveAsync(session, started, company, "reports:read", "reports:approve");

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, "permission_not_held");   // M11
        Assert.Null((await PendingRowAsync(started.Handle)).Decision);
    }

    [Fact]
    public async Task Approve_answers_the_issuers_authorize_path_with_every_parameter_and_a_ticket()
    {
        var (company, _, session) = await PersonAsync();
        var started = await StartAsync();

        using var response = await ApproveAsync(session, started, company);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var redirect = (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
            .GetProperty("redirect_to").GetString()!;
        Assert.StartsWith("http://localhost:8080/auth/oauth/authorize?", redirect, StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(new Uri(redirect).Query);
        Assert.Equal(started.Query.ClientId, query["client_id"].ToString());
        Assert.Equal(started.Query.RedirectUri, query["redirect_uri"].ToString());
        Assert.Equal(started.Query.CodeChallenge, query["code_challenge"].ToString());
        Assert.Equal(started.Query.State, query["state"].ToString());
        var ticket = query["approval"].ToString();
        var row = await PendingRowAsync(started.Handle);
        Assert.Equal("approved", row.Decision);
        Assert.Equal(company, row.CompanyId);
        Assert.Equal(["reports:read"], Assert.IsType<string[]>(row.ApprovedPermissions));
        Assert.Equal(AgentSecrets.Hash(ticket), row.TicketHash);
        Assert.Equal(Clock.GetUtcNow().AddMinutes(2), row.TicketExpiresAt!.Value, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Deny_writes_consent_denied_and_answers_a_ticket()
    {
        var (_, userId, session) = await PersonAsync();
        var started = await StartAsync();

        using var response = await DenyAsync(session, started);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("denied", (await PendingRowAsync(started.Handle)).Decision);
        var row = await SingleAsync("agent.consent_denied");
        Assert.Equal(userId, row.ActorUserId);
        Assert.Contains(started.ClientId, row.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_agent_token_is_401()
    {
        var (company, _, session) = await PersonAsync();
        var tokens = await TokensAsync(await CodeAsync(session, company));
        var started = await StartAsync();

        using var response = await ConsentAsync(HttpMethod.Get, RequestPath(started.Handle),
            session with { AccessToken = tokens.AccessToken }, started);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
