using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.Server.Account;
using Auth.Server.Api;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;
using Auth.Server.Email;
using Auth.Server.Requests;
using Auth.Server.Sessions;
using Auth.Server.Tenancy;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → The approval API (D56, D58, D59). The person's bearer token (audience Auth:Tokens:Audience, so an agent token is 401), the
/// request's own binding cookie, and for approve the confirmation window. The handle is never logged.
/// </summary>
public static class ConsentEndpoints
{
    private const string Feature = " Exists only when the manifest turns AI agents on (mcp.enabled).";

    public static IEndpointRouteBuilder MapConsentApi(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var requests = app.MapGroup(McpPaths.Requests).RequireAuthorization().WithTags("Agents");
        requests.MapGet("{handle}", GetAsync)
            .WithDescription(
                "The consent page's read of a pending authorization request (spec 0023): who asks, for which resource, and the companies the person "
                + "may grant it for. Needs the person's token and the request's binding cookie." + Feature)
            .Produces<ConsentRequestView>()
            .ProducesError(StatusCodes.Status403Forbidden, AgentErrors.RequestNotYours)
            .ProducesError(StatusCodes.Status404NotFound, TenancyErrors.NotFound)
            .ProducesError(StatusCodes.Status401Unauthorized, TenancyErrors.SessionRequired)
            .ProducesGuarded();
        requests.MapPost("{handle}/approve", ApproveAsync)
            .WithDescription(
                "Approves the request for one company with the permissions the person picks, inside the confirmation window. The answer is the "
                + "address the page sends the browser to." + Feature)
            .ReadsJson<ConsentApproval>()
            .Produces<ConsentRedirect>()
            .ProducesError(StatusCodes.Status400BadRequest, TenancyErrors.InvalidRequest, ApiKeyErrors.InvalidPermissions)
            .ProducesError(
                StatusCodes.Status403Forbidden, TenancyErrors.ConfirmationRequired, TenancyErrors.NoMembership, TenancyErrors.PermissionNotHeld,
                AgentErrors.RequestNotYours)
            .ProducesError(StatusCodes.Status404NotFound, TenancyErrors.NotFound)
            .ProducesError(StatusCodes.Status401Unauthorized, TenancyErrors.SessionRequired)
            .ProducesGuarded();
        requests.MapPost("{handle}/deny", DenyAsync)
            .WithDescription("Denies the request. The answer is the address the page sends the browser to, with access_denied for the agent." + Feature)
            .Produces<ConsentRedirect>()
            .ProducesError(StatusCodes.Status403Forbidden, AgentErrors.RequestNotYours)
            .ProducesError(StatusCodes.Status404NotFound, TenancyErrors.NotFound)
            .ProducesError(StatusCodes.Status401Unauthorized, TenancyErrors.SessionRequired)
            .ProducesGuarded();
        return app;
    }

    public static async Task<IResult> GetAsync(
        string handle, HttpContext http, ConsentService consent, AuthDbContext db, MembershipReader memberships)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(consent);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(memberships);

        var (request, userId, refusal) = await EnterAsync(handle, http, consent);
        if (refusal is not null)
        {
            return refusal;
        }

        var cancellationToken = http.RequestAborted;
        var client = await db.AgentClients.AsNoTracking().SingleAsync(c => c.ApplicationId == request!.ApplicationId, cancellationToken);
        var redirect = new Uri(JsonSerializer.Deserialize<Dictionary<string, string>>(request!.Parameters)!["redirect_uri"]);
        _ = Guid.TryParse(http.User.FindFirst(TenantClaims.OrgId)?.Value, out var current);
        var companies = (await memberships.ListAsync(userId, cancellationToken))
            .Select(t => new ConsentCompany(
                t.CompanyId.ToString(), t.CompanyName, t.Kind == CompanyKind.Personal ? "personal" : "organization", t.CompanyId == current,
                [.. request.RequestedPermissions.Where(t.Holds)]))
            .ToList();
        return ApiResults.Ok(new ConsentRequestView(
            new ConsentClient(
                client.ClientId, client.Name, client.Method,
                client.Method == AgentClient.MetadataDocument ? new Uri(client.ClientId).IdnHost : null,
                redirect.IdnHost, RedirectUriRule.IsLoopback(redirect)),
            request.Resource, request.RequestedPermissions, companies, request.ExpiresAt));
    }

    public static async Task<IResult> ApproveAsync(
        string handle, HttpContext http, ConsentService consent, AuthDbContext db, IOpenIddictTokenManager tokens, MembershipReader memberships,
        TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(consent);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(memberships);
        ArgumentNullException.ThrowIfNull(clock);

        var (request, userId, refusal) = await EnterAsync(handle, http, consent);
        if (refusal is not null)
        {
            return refusal;
        }

        var cancellationToken = http.RequestAborted;

        // 1. The confirmation window of this device's session (spec 0012; Decision 9).
        var read = await SettingsCallers.ReadAsync(http, db, tokens, memberships, clock, cancellationToken);
        if (read.Caller is not { } caller)
        {
            return read.Refusal!;
        }

        if (!caller.Session.IsConfirmedAt(StorableTime.Now(clock)))
        {
            return ApiResults.Error(TenancyErrors.ConfirmationRequired);
        }

        // 2. and 3. The body: a company of the person, and permissions among the requested ones.
        var body = await ReadApprovalAsync(http);
        if (body is null || !Guid.TryParse(body.OrgId, out var companyId))
        {
            return ApiResults.InvalidRequest();
        }

        if (await memberships.ReadInCompanyAsync(userId, companyId, cancellationToken) is null)
        {
            return ApiResults.Error(TenancyErrors.NoMembership);
        }

        var permissions = body.Permissions ?? [];
        if (permissions.Count == 0 || permissions.Distinct(StringComparer.Ordinal).Count() != permissions.Count
            || permissions.Any(p => !request!.RequestedPermissions.Contains(p, StringComparer.Ordinal)))
        {
            return ApiResults.Error(ApiKeyErrors.InvalidPermissions);
        }

        // 4. Under the company lock (M2: either kind), the membership and every permission again (safety rule 1; M11: 403).
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await ConsentIssuer.LockSpaceAsync(db, userId, companyId, cancellationToken)
            || await memberships.ReadInCompanyAsync(userId, companyId, cancellationToken) is not { } tenant)
        {
            return ApiResults.Error(TenancyErrors.NoMembership);
        }

        // The session and its window again, under the lock: the wait for the lock can outlast either (as OrgKeyService.CreateAsync reads them).
        var now = StorableTime.Now(clock);
        var session = await DeviceSessions.ReadAsync(db, caller.Session.TokenId, userId, now, cancellationToken, caller.Session.Company);
        if (session is null)
        {
            return ApiResults.Error(TenancyErrors.SessionRequired);
        }

        if (!session.IsConfirmedAt(now))
        {
            return ApiResults.Error(TenancyErrors.ConfirmationRequired);
        }

        if (!permissions.All(tenant.Holds))
        {
            return ApiResults.Error(TenancyErrors.PermissionNotHeld);
        }

        var ticket = await consent.DecideAsync(request!, userId, PendingAgentRequest.Approved, companyId, [.. permissions], cancellationToken);
        if (ticket is null)
        {
            return ApiResults.NotFound();
        }

        await transaction.CommitAsync(cancellationToken);
        return ApiResults.Ok(new ConsentRedirect(consent.RedirectTo(request!, ticket)));
    }

    public static async Task<IResult> DenyAsync(string handle, HttpContext http, ConsentService consent, AuthDbContext db, AuditLog audit)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(consent);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(audit);

        var (request, userId, refusal) = await EnterAsync(handle, http, consent);
        if (refusal is not null)
        {
            return refusal;
        }

        var cancellationToken = http.RequestAborted;
        var client = await db.AgentClients.AsNoTracking().SingleAsync(c => c.ApplicationId == request!.ApplicationId, cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var ticket = await consent.DecideAsync(request!, userId, PendingAgentRequest.Denied, null, null, cancellationToken);
        if (ticket is null)
        {
            return ApiResults.NotFound();
        }

        audit.Stage(new AuditEntry
        {
            Kind = AuditKinds.AgentConsentDenied,
            ActorUserId = userId,
            SubjectUserId = userId,
            Details = new Dictionary<string, object?>
            {
                ["client_id"] = client.ClientId,
                ["client_name"] = client.Name,
                ["resource"] = request!.Resource,
            },
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ApiResults.Ok(new ConsentRedirect(consent.RedirectTo(request, ticket)));
    }

    /// <summary>The checks common to the three calls, in their order: the request (404), the cookie and the account (403).</summary>
    private static async Task<(PendingAgentRequest? Request, Guid UserId, IResult? Refusal)> EnterAsync(
        string handle, HttpContext http, ConsentService consent)
    {
        if (!Guid.TryParse(http.User.FindFirst(Claims.Subject)?.Value, out var userId))
        {
            return (null, default, ApiResults.Error(TenancyErrors.SessionRequired));
        }

        if (await consent.FindAsync(handle, http.RequestAborted) is not { } request)
        {
            return (null, userId, ApiResults.NotFound());
        }

        return await consent.OwnsAsync(http, request, userId, http.RequestAborted)
            ? (request, userId, null)
            : (null, userId, ApiResults.Error(AgentErrors.RequestNotYours));
    }

    private static async Task<ConsentApproval?> ReadApprovalAsync(HttpContext http)
    {
        if (!http.Request.HasJsonContentType() || http.Request.ContentLength is > JsonObjectBody.MaxBytes)
        {
            return null;
        }

        // Review 1, P2-15: a chunked body has no Content-Length, so the limit is counted while reading too; one byte past it refuses.
        var bytes = await JsonObjectBody.ReadBoundedAsync(http.Request.Body, JsonObjectBody.MaxBytes, http.RequestAborted);
        if (bytes is null)
        {
            return null;
        }

        var options = http.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
        try
        {
            return JsonSerializer.Deserialize<ConsentApproval>(bytes, options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
