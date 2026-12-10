using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.Server.Agents;
using Auth.Server.Email;
using Auth.Server.Tenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>
/// The base of spec 0023's flow tests (plan 0023): the feature on, one resource, the consent URL, and the metadata client answered by
/// <see cref="Metadata"/>. A test may still configure the host (WithRemoteAddressHeader, WithSetting) before its first request.
/// </summary>
public abstract class AgentTestBase : AuditTestBase
{
    protected AgentTestBase(PostgresFixture postgres, KeyMaterialFixture keys, bool selfRegistration = true, bool dynamicRegistration = true,
        string? secondResource = null)
        : base(postgres, keys)
    {
        Factory.WithMcp(selfRegistration, dynamicRegistration).WithoutHostedService<AgentGrantPruningService>();
        if (secondResource is not null)
        {
            Factory.WithSetting(McpSettings.ResourcesKey + ":1", secondResource);
        }

        Factory
            .WithServices(services => services.AddHttpClient(MetadataHttpClient.Name).ConfigurePrimaryHttpMessageHandler(() => Metadata))
            .WithServices(services => services.AddSingleton<IStartupFilter, RawTargetFilter>());
    }

    public const string RawTargetHeader = "X-Test-Raw-Target";

    /// <summary>
    /// The test server leaves <c>IHttpRequestFeature.RawTarget</c> empty, as Kestrel does not: this fills it from the target the test
    /// sent in <see cref="RawTargetHeader"/> (the unescaped path is all the test server keeps), else from the path and query.
    /// </summary>
    protected sealed class RawTargetFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                var feature = context.Features.Get<IHttpRequestFeature>()!;
                feature.RawTarget = context.Request.Headers.TryGetValue(RawTargetHeader, out var raw)
                    ? raw.ToString()
                    : context.Request.Path.Value + context.Request.QueryString.Value;
                return nextMiddleware(context);
            });
            next(app);
        };
    }

    protected FakeMetadataServer Metadata { get; } = new();

    /// <summary>Resolves a metadata-document client as the authorization endpoint would, from the address prefix given.</summary>
    protected async Task<string?> ResolveAsync(string url, string? prefix = "203.0.113.7/32")
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ClientMetadataResolver>()
            .ResolveAsync(url, prefix, TestContext.Current.CancellationToken);
    }

    /// <summary>Creates <paramref name="count"/> dynamic clients registered from <paramref name="prefix"/>, as the register endpoint would.</summary>
    protected async Task SeedClientsAsync(string? prefix, int count)
    {
        for (var i = 0; i < count; i++)
        {
            await using var scope = Factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AgentClientStore>().CreateAsync(
                new NewAgentClient(RegistrationEndpoint.NewClientId(), AgentClient.Dynamic, "Seeded " + i, null, [AgentFlows.LoopbackRedirect],
                    prefix, null),
                TestContext.Current.CancellationToken);
        }
    }

    protected Task<AgentClient?> ClientRowAsync(string clientId) =>
        InDbAsync(db => db.AgentClients.AsNoTracking().SingleOrDefaultAsync(c => c.ClientId == clientId, TestContext.Current.CancellationToken));

    private HttpClient? _agent;

    /// <summary>The browser's and the agent's client: never follows a redirect.</summary>
    protected HttpClient Agent => _agent ??= AgentFlows.NoRedirectClient(Factory);

    protected AgentBrowser Browser { get; } = new();

    protected async Task<string> RegisterAsync(string redirect = AgentFlows.LoopbackRedirect, string applicationType = "native")
    {
        var (response, body) = await AgentFlows.RegisterAsync(Client, AgentFlows.RegistrationBody(redirects: [redirect], applicationType: applicationType));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return body.GetProperty("client_id").GetString()!;
    }

    /// <summary>A valid request for <paramref name="clientId"/> from port 33418 of the loopback redirect, with a fresh verifier.</summary>
    protected static AuthorizeQuery Query(string clientId, string redirect = "http://127.0.0.1:33418/callback")
    {
        var verifier = AgentFlows.NewVerifier();
        return new AuthorizeQuery(clientId, redirect, AgentFlows.ChallengeOf(verifier), Verifier: verifier);
    }

    protected async Task<HttpResponseMessage> AuthorizeAsync(AuthorizeQuery query, AgentBrowser? browser = null) =>
        await AuthorizeRawAsync(McpPaths.Authorize + query, browser);

    protected async Task<HttpResponseMessage> AuthorizeRawAsync(string pathAndQuery, AgentBrowser? browser = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, pathAndQuery);
        request.Headers.Add(RawTargetHeader, pathAndQuery);
        (browser ?? Browser).AddTo(request);
        var response = await Agent.SendAsync(request, TestContext.Current.CancellationToken);
        (browser ?? Browser).Apply(response);
        return response;
    }

    public sealed record Started(string ClientId, AuthorizeQuery Query, string Handle, string Label);

    /// <summary>A first arrival in <paramref name="browser"/> (the test's own by default); registers a client when no query is given.</summary>
    protected async Task<Started> StartAsync(AuthorizeQuery? query = null, AgentBrowser? browser = null)
    {
        query ??= Query(await RegisterAsync());
        var before = (browser ?? Browser).BindingCookies.ToHashSet(StringComparer.Ordinal);
        using var response = await AuthorizeAsync(query, browser);
        var handle = AgentFlows.HandleOf(response);
        var cookie = Assert.Single((browser ?? Browser).BindingCookies, c => !before.Contains(c));
        return new Started(query.ClientId, query, handle, cookie[BindingCookies.Prefix.Length..]);
    }

    protected Task<PendingAgentRequest> PendingRowAsync(string handle)
    {
        var hash = AgentSecrets.Hash(handle);
        return InDbAsync(db => db.PendingAgentRequests.AsNoTracking().SingleAsync(r => r.HandleHash == hash, TestContext.Current.CancellationToken));
    }

    /// <summary>An organization member (who also has a personal space) signed in now; with no permissions given, an admin (*).</summary>
    protected async Task<(Guid Company, Guid UserId, SessionApi.Session Session)> PersonAsync(
        string email = "person@acme.test", params string[] permissions)
    {
        var company = await CreateCompanyAsync("Acme " + email);
        Guid user;
        if (permissions.Length == 0)
        {
            user = await AddMemberAsync(company, email, "admin");
        }
        else
        {
            var role = await AddRoleAsync(company, "Role " + email, permissions);
            user = await AddMemberAsync(company, email, "user");
            await SetMemberRoleAsync(user, role);
        }

        await AddPersonalSpaceAsync(user);
        return (company, user, await SessionApi.LoginAsync(Client, email, UserPassword));
    }

    /// <summary>A call of the approval API as the consent page makes it: bearer token, auth_rt, and the request's binding cookie.</summary>
    protected async Task<HttpResponseMessage> ConsentAsync(
        HttpMethod method, string path, SessionApi.Session? session, Started? started, object? body = null, string? label = null, HttpContent? content = null,
        HttpClient? host = null)
    {
        using var request = new HttpRequestMessage(method, path)
        {
            Content = content ?? (body is null ? null : JsonContent.Create(body)),
        };
        if (session is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        }

        var cookies = new List<string>();
        if (session is not null)
        {
            cookies.Add($"{SessionApi.CookieName}={session.RefreshToken}");
        }

        var name = label is null ? started is null ? null : BindingCookies.NameOf(started.Label) : BindingCookies.NameOf(label);
        if (name is not null && Browser.Cookies.TryGetValue(name, out var value))
        {
            cookies.Add($"{name}={value}");
        }

        if (cookies.Count > 0)
        {
            request.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", cookies));
        }

        return await (host ?? Client).SendAsync(request, TestContext.Current.CancellationToken);
    }

    protected static string RequestPath(string handle) => McpPaths.Requests + "/" + handle;

    protected Task<HttpResponseMessage> GetRequestAsync(SessionApi.Session session, Started started) =>
        ConsentAsync(HttpMethod.Get, RequestPath(started.Handle), session, started);

    protected Task<HttpResponseMessage> ApproveAsync(SessionApi.Session session, Started started, Guid company, params string[] permissions) =>
        ConsentAsync(HttpMethod.Post, RequestPath(started.Handle) + "/approve", session, started,
            new { org_id = company.ToString(), permissions = permissions.Length == 0 ? ["reports:read"] : permissions });

    protected Task<HttpResponseMessage> DenyAsync(SessionApi.Session session, Started started) =>
        ConsentAsync(HttpMethod.Post, RequestPath(started.Handle) + "/deny", session, started);

    public sealed record Approved(Started Started, string RedirectTo);

    public sealed record Coded(Started Started, string Code, Guid Company);

    protected async Task<Approved> ApprovedAsync(SessionApi.Session session, Guid company, AuthorizeQuery? query = null, params string[] permissions)
    {
        var started = await StartAsync(query);
        using var response = await ApproveAsync(session, started, company, permissions);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return new Approved(started, body.GetProperty("redirect_to").GetString()!);
    }

    /// <summary>The browser loads redirect_to: the issuer's host is not the test server's, so its path and query are sent.</summary>
    protected Task<HttpResponseMessage> FollowAsync(string redirectTo, AgentBrowser? browser = null) =>
        AuthorizeRawAsync(AgentFlows.PathAndQuery(redirectTo), browser);

    protected async Task<Coded> CodeAsync(SessionApi.Session session, Guid company, AuthorizeQuery? query = null, params string[] permissions)
    {
        var approved = await ApprovedAsync(session, company, query, permissions);
        using var response = await FollowAsync(approved.RedirectTo);
        var answer = AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri);
        return new Coded(approved.Started, answer["code"].ToString(), company);
    }

    public sealed record AgentTokens(string AccessToken, string RefreshToken, Guid GrantId);

    protected async Task<HttpResponseMessage> TokenAsync(IReadOnlyDictionary<string, string> form)
    {
        using var content = new FormUrlEncodedContent(form);
        return await Agent.PostAsync(McpPaths.Token, content, TestContext.Current.CancellationToken);
    }

    protected static Dictionary<string, string> CodeForm(Coded coded) => new(StringComparer.Ordinal)
    {
        ["grant_type"] = "authorization_code",
        ["code"] = coded.Code,
        ["code_verifier"] = coded.Started.Query.Verifier!,
        ["redirect_uri"] = coded.Started.Query.RedirectUri!,
        ["client_id"] = coded.Started.ClientId,
        ["resource"] = coded.Started.Query.Resource!,
    };

    protected async Task<AgentTokens> TokensAsync(Coded coded)
    {
        using var response = await TokenAsync(CodeForm(coded));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var access = body.GetProperty("access_token").GetString()!;
        var grantId = Guid.Parse(new JsonWebTokenHandler().ReadJsonWebToken(access).GetClaim("grant_id").Value);
        return new AgentTokens(access, body.GetProperty("refresh_token").GetString()!, grantId);
    }

    protected Task<HttpResponseMessage> RefreshAsync(string refreshToken, string clientId, string? resource = null, string? scope = null)
    {
        var form = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["client_id"] = clientId,
        };
        if (resource is not null)
        {
            form["resource"] = resource;
        }

        if (scope is not null)
        {
            form["scope"] = scope;
        }

        return TokenAsync(form);
    }

    /// <summary>Spec 0023 → Connected agents: the five conditions of a live grant, read from the database.</summary>
    protected Task<bool> IsLiveAsync(Guid grantId)
    {
        var now = Clock.GetUtcNow();
        return InDbAsync(db => db.AgentGrants.AsNoTracking().AnyAsync(g => g.Id == grantId && g.FirstUsedAt != null && g.RevokedAt == null
            && g.ExpiresAt > now && g.RefreshExpiresAt > now
            && db.Set<OpenIddict.EntityFrameworkCore.Models.OpenIddictEntityFrameworkCoreAuthorization>()
                .Any(a => a.Id == g.AuthorizationId && a.Status == "valid"), TestContext.Current.CancellationToken));
    }

    protected async Task<AgentPruneCounts> RunAgentPrunerAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AgentGrantPruner>().RunAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A call of Auth Core's own API as a signed-in person makes it: the bearer token and the auth_rt cookie.</summary>
    protected async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? access, string? refresh)
    {
        using var request = SettingsApi.Request(method, path, access, refresh);
        return await Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    protected async Task<List<JsonElement>> AgentsAsync(SessionApi.Session session, string path)
    {
        using var response = await SendAsync(HttpMethod.Get, path, session.AccessToken, session.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return [.. (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("agents").EnumerateArray()];
    }

    /// <summary>The person's personal space, straight in the database; made when the person has none (a member added by AddMemberAsync).</summary>
    protected Task<Guid> PersonalSpaceAsync(Guid userId) =>
        InDbAsync(async db =>
        {
            var existing = await db.Memberships.AsNoTracking()
                .Where(m => m.UserId == userId && db.Companies.Any(c => c.Id == m.CompanyId && c.Kind == CompanyKind.Personal))
                .Select(m => (Guid?)m.CompanyId)
                .FirstOrDefaultAsync(TestContext.Current.CancellationToken);
            if (existing is { } id)
            {
                return id;
            }

            var space = PersonalSpaces.Add(db, userId, StorableTime.Now(Clock));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            return space;
        });

    /// <summary>Deletes a company the way the operator's delete-org command does: through CompanyDeletionService.</summary>
    protected async Task DeleteCompanyThroughTheServiceAsync(Guid company, string name)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var outcome = await scope.ServiceProvider.GetRequiredService<CompanyDeletionService>()
            .DeleteAsync(Actor.Operator, company, name, TestContext.Current.CancellationToken);
        Assert.True(outcome.Succeeded, outcome.Error);
    }

    /// <summary>Runs the operator's command on this test's database and manifest.</summary>
    protected async Task<(int Code, string Output, string Error)> RunCliAsync(params string[] args)
    {
        var run = await OperatorCli.RunAsync(Factory, args);
        return (run.Exit, run.Out, run.Error);
    }

    /// <summary>
    /// No column of the tables of spec 0023, of OpenIddict's tokens and authorizations, or of the audit log holds one of the values: each
    /// row is read whole as JSON. OpenIddict stores a reference token's hash in ReferenceId, never the value, so the value is not found.
    /// </summary>
    protected async Task AssertNoColumnHoldsAsync(params string[] values)
    {
        foreach (var table in new[]
        {
            "PendingAgentRequests", "AgentGrants", "AgentClients", "OpenIddictTokens", "OpenIddictAuthorizations", "audit_events",
        })
        {
            // A fixed table name from the list above, never input: concatenated, as EF1002 refuses an interpolated raw query.
#pragma warning disable EF1003
            var rows = await InDbAsync(db => db.Database
                .SqlQueryRaw<string>("SELECT row_to_json(t)::text AS \"Value\" FROM \"" + table + "\" t")
                .ToListAsync(TestContext.Current.CancellationToken));
#pragma warning restore EF1003
            Assert.NotEmpty(rows);
            foreach (var value in values)
            {
                Assert.False(rows.Any(r => r.Contains(value, StringComparison.Ordinal)), $"A row of {table} holds a secret.");
            }
        }
    }

    public sealed record LoggedSecrets(string ClientId, IReadOnlyList<string> InUrls, IReadOnlyList<string> Never);

    /// <summary>
    /// A full flow with a refresh, then a denied request, an approval refused to another account, and the code sent again (refused, and
    /// the grant ends); then a refresh token used twice, a grant revoked by the person, a pruner run and a client blocked by the operator.
    /// InUrls: the handle and the approval ticket, which travel in a URL (residual risk 94). Never: the rest.
    /// </summary>
    protected async Task<LoggedSecrets> RunEverySecretPathAsync()
    {
        var (company, _, session) = await PersonAsync();
        var (_, _, stranger) = await PersonAsync("stranger@acme.test");
        var approved = await ApprovedAsync(session, company);
        var binding = Browser.Cookies[BindingCookies.NameOf(approved.Started.Label)];
        var ticket = QueryHelpers.ParseQuery(new Uri(approved.RedirectTo).Query)["approval"].ToString();
        using var follow = await FollowAsync(approved.RedirectTo);
        var coded = new Coded(approved.Started, AgentFlows.ClientAnswerOf(follow, approved.Started.Query.RedirectUri)["code"].ToString(), company);
        var tokens = await TokensAsync(coded);
        using var refreshed = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);
        var next = (await refreshed.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
            .GetProperty("refresh_token").GetString()!;

        var denied = await StartAsync();
        (await DenyAsync(session, denied)).Dispose();
        var refused = await StartAsync();
        (await GetRequestAsync(session, refused)).Dispose();   // binds the request to the person
        using (var notYours = await ApproveAsync(stranger, refused, company))
        {
            Assert.Equal(HttpStatusCode.Forbidden, notYours.StatusCode);
        }

        using (var again = await TokenAsync(CodeForm(coded)))
        {
            Assert.Equal("invalid_grant", AgentFlows.ErrorOf(again));
        }

        // A refresh token presented a second time: reuse, the grant ends.
        var reused = await TokensAsync(await CodeAsync(session, company));
        using (var rotated = await RefreshAsync(reused.RefreshToken, (await GrantClientAsync(reused.GrantId))))
        {
            Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        }

        Clock.Advance(Auth.Server.Sessions.SessionPolicy.ReuseLeeway + TimeSpan.FromSeconds(1));
        using (var reuse = await RefreshAsync(reused.RefreshToken, (await GrantClientAsync(reused.GrantId))))
        {
            Assert.Equal("invalid_grant", AgentFlows.ErrorOf(reuse));
        }

        // The person revokes a grant, the clock passes the pruner's age, the pruner runs, the operator blocks a client with a live grant.
        var revoked = await TokensAsync(await CodeAsync(session, company));
        using (var revoke = await SendAsync(HttpMethod.Delete, McpPaths.AccountAgents + "/" + revoked.GrantId, session.AccessToken, session.RefreshToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        }

        var blockedCoded = await CodeAsync(session, company);
        var blocked = await TokensAsync(blockedCoded);
        Assert.Equal(AdminCliExitDone, (await RunCliAsync("block-client", "--client", blockedCoded.Started.ClientId)).Code);
        Clock.Advance(TimeSpan.FromDays(2));
        await RunAgentPrunerAsync();

        return new LoggedSecrets(
            coded.Started.ClientId,
            [approved.Started.Handle, ticket, denied.Handle, refused.Handle],
            [binding, coded.Code, tokens.AccessToken, tokens.RefreshToken, next, denied.Label, refused.Label,
                reused.AccessToken, reused.RefreshToken, revoked.AccessToken, revoked.RefreshToken, blocked.AccessToken, blocked.RefreshToken,
                blockedCoded.Code]);
    }

    private const int AdminCliExitDone = 0;

    private Task<string> GrantClientAsync(Guid grantId) =>
        InDbAsync(db => db.AgentGrants.AsNoTracking().Where(g => g.Id == grantId)
            .Select(g => db.AgentClients.Where(c => c.ApplicationId == g.ApplicationId).Select(c => c.ClientId).First())
            .SingleAsync(TestContext.Current.CancellationToken));

    /// <summary>Creates an operator client through the operator's add-client command.</summary>
    protected async Task<string> AddOperatorClientAsync(string name)
    {
        var (code, output, error) = await RunCliAsync("add-client", "--name", name, "--redirect-uri", AgentFlows.LoopbackRedirect);
        Assert.True(code == 0, error);
        return output.Trim();
    }

    /// <summary>Removes a member the way the operator's remove-member command does (force: the last admin may go too).</summary>
    protected async Task RemoveMemberThroughTheServiceAsync(Guid company, Guid userId)
    {
        using var scope = Factory.Services.CreateScope();
        var outcome = await scope.ServiceProvider.GetRequiredService<MemberService>()
            .RemoveAsync(Actor.Operator, company, userId, force: true, TestContext.Current.CancellationToken);
        Assert.True(outcome.Succeeded, outcome.Error);
    }

    /// <summary>Changes the person's password through spec 0012's endpoint, as <c>AccountPasswordTests</c> does.</summary>
    protected async Task ChangePasswordAsync(SessionApi.Session session)
    {
        using var response = await SettingsApi.ChangePassword(Client, session, UserPassword, UserPassword + "-changed");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>Resets the password through the mail link, as <c>ResetPasswordTests</c> does.</summary>
    protected async Task ResetPasswordAsync(string email)
    {
        using (var forgot = await AccountApi.Forgot(Client, email))
        {
            await AccountApi.AssertEmptyAsync(forgot, HttpStatusCode.Accepted);
        }

        await DispatchAsync();
        using var reset = await AccountApi.Reset(Client, TokenIn(Mail.Sent[^1]), UserPassword + "-reset");
        await AccountApi.AssertEmptyAsync(reset, HttpStatusCode.NoContent);
    }

    /// <summary>Gives a person another role in one company; the person also has a personal space, so the one-argument helper would not do.</summary>
    protected Task SetRoleInAsync(Guid userId, Guid company, Guid roleId) =>
        InDbAsync(db => db.Memberships.Where(m => m.UserId == userId && m.CompanyId == company)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.RoleId, roleId), TestContext.Current.CancellationToken));

    /// <summary>Deletes a company's memberships, roles and row in one transaction that holds the company's lock.</summary>
    protected async Task DeleteCompanyAsync(Guid company)
    {
        await using var held = await HeldLock.CompanyAsync(Factory, company);
        await held.DeleteCompanyAsync(company);
        await held.ReleaseAsync();
    }

    /// <summary>Opens a transaction on a separate context that holds the company's row lock until it is committed or disposed.</summary>
    protected async Task<(AuthDbContext Db, IDbContextTransaction Transaction)> HoldCompanyLockAsync(Guid company)
    {
        var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var transaction = await db.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        Assert.True(await CompanyLock.AcquireSpaceAsync(db, company, TestContext.Current.CancellationToken));
        return (db, transaction);
    }

    /// <summary>
    /// Waits until exactly one backend of this test's database waits on a lock (the existing helper counts only
    /// <c>datname = current_database()</c>, so another test class's work never releases it early); fails at once if
    /// <paramref name="pending"/> finished without queueing.
    /// </summary>
    protected Task WaitForLockWaitAsync(Task<HttpResponseMessage> pending) => HeldLock.WaitForWaitersAsync(Factory, 1, pending);

    public override async ValueTask DisposeAsync()
    {
        _agent?.Dispose();
        await base.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
