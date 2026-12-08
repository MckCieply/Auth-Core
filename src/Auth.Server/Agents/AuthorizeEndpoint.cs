using Auth.Infrastructure.Persistence;
using Auth.Server.Email;
using Auth.Server.Tenancy;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Authorization endpoint, steps 2 and 3: the passthrough endpoint behind OpenIddict's validation. A request without
/// approval is a first arrival: it is stored, bound to this browser and handed to the consent URL. A request with approval is the second
/// arrival (Task 14).
/// </summary>
public static partial class AuthorizeEndpoint
{
    public static readonly TimeSpan PendingLifetime = TimeSpan.FromMinutes(10);

    public static async Task<IResult> HandleAsync(
        HttpContext http, AuthDbContext db, AgentClientStore clients, McpFeature feature, ManifestHolder manifest, IWebHostEnvironment environment,
        TimeProvider clock, ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(feature);
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(loggers);

        if (!IsExactPath(http))
        {
            // A browser keeps a cookie by the exact path it was set for, and the cap counts only the cookies the request carries: a
            // spelling the routing accepts but a browser sends no cookie to (other case, %6F, a trailing slash) would set cookies uncounted.
            return ConsentError(http, feature, AgentErrors.InvalidRequest);
        }

        var query = http.Request.Query;
        if (query.ContainsKey(AuthorizeParameters.Approval))
        {
            return await SecondArrivalAsync(http, db, feature, environment, clock);
        }

        var cancellationToken = http.RequestAborted;
        if (await clients.FindByClientIdAsync(query["client_id"].ToString(), cancellationToken) is not { } client)
        {
            // An OpenIddict application that is not an agent's client (none exists today) has no consent screen.
            return ConsentError(http, feature, AgentErrors.InvalidClient);
        }

        var now = StorableTime.Now(clock);
        var handle = AgentSecrets.New();
        var binding = AgentSecrets.New();
        var label = AgentSecrets.NewLabel();
        db.PendingAgentRequests.Add(new PendingAgentRequest
        {
            Id = Guid.CreateVersion7(),
            HandleHash = AgentSecrets.Hash(handle),
            BindingHash = AgentSecrets.Hash(binding),
            CookieLabel = label,
            ApplicationId = client.ApplicationId,
            Parameters = AuthorizeParameters.Serialize(query),
            Resource = ResourceUris.Match(query["resource"].ToString(), feature.Settings.Resources)
                ?? throw new InvalidOperationException("A checked request has no configured resource."),
            RequestedPermissions = [.. AuthorizeParameters.RequestedPermissions(query["scope"], AgentScopes.ProductPermissions(manifest.Current))
                ?? throw new InvalidOperationException("A checked request has an invalid scope.")],
            CreatedAt = now,
            ExpiresAt = now + PendingLifetime,
        });
        await db.SaveChangesAsync(cancellationToken);

        var development = environment.IsDevelopment();
        await BindingCookies.CleanUpAsync(http, db, now, development, cancellationToken);
        http.Response.Cookies.Append(BindingCookies.NameOf(label), binding, BindingCookies.Options(development));
        await TouchAsync(clients, client.ApplicationId, now, loggers);
        return Found(http, QueryHelpers.AddQueryString(feature.ConsentUrl.AbsoluteUri, "request", handle));
    }

    /// <summary>
    /// Step 3. The ticket is consumed by one conditional update before anything is issued, so a second use finds nothing. Every failure is
    /// invalid_request to the consent URL. The cookie is deleted in both answers of a decision.
    /// </summary>
    private static async Task<IResult> SecondArrivalAsync(
        HttpContext http, AuthDbContext db, McpFeature feature, IWebHostEnvironment environment, TimeProvider clock)
    {
        var query = http.Request.Query;
        var cancellationToken = http.RequestAborted;
        var now = StorableTime.Now(clock);
        var hash = AgentSecrets.Hash(query[AuthorizeParameters.Approval].ToString());
        var request = await db.PendingAgentRequests.AsNoTracking()
            .SingleOrDefaultAsync(r => r.TicketHash == hash && r.Decision != null && r.ConsumedAt == null && r.TicketExpiresAt > now, cancellationToken);
        if (request is null
            || !BindingCookies.IsOwnedBy(http.Request, request)
            || !AuthorizeParameters.SameAs(request.Parameters, query))
        {
            return ConsentError(http, feature, AgentErrors.InvalidRequest);
        }

        var issuer = http.RequestServices.GetRequiredService<ConsentIssuer>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var spaceThere = await issuer.LockForIssueAsync(request, cancellationToken);
        var consumed = await db.PendingAgentRequests
            .Where(r => r.Id == request.Id && r.Decision == request.Decision && r.ConsumedAt == null && r.TicketExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ConsumedAt, now), cancellationToken);
        if (consumed != 1)
        {
            return ConsentError(http, feature, AgentErrors.InvalidRequest);
        }

        BindingCookies.Delete(http.Response, request.CookieLabel, environment.IsDevelopment());
        AgentAuthorizationErrorRedirect.MarkDecision(http);
        var issue = request.Decision == PendingAgentRequest.Approved && spaceThere
            ? await issuer.IssueAsync(request, cancellationToken)
            : new ConsentIssue(null);
        await transaction.CommitAsync(cancellationToken);

        if (issue.Principal is null)
        {
            return Results.Forbid(
                new AuthenticationProperties(new Dictionary<string, string?>
                {
                    [OpenIddictServerAspNetCoreConstants.Properties.Error] = OpenIddictConstants.Errors.AccessDenied,
                    [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "The person did not authorize this agent.",
                }),
                [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
        }

        return Results.SignIn(issue.Principal, null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    /// <summary>
    /// Whether the request line names exactly <see cref="McpPaths.Authorize"/>: case-sensitive, not percent-encoded, no trailing slash.
    /// An absolute-form target (<c>GET http://host/auth/oauth/authorize</c>) is refused too: only a client that talks to a proxy sends
    /// one, and the shipped proxies forward origin-form, so this fails closed with no real effect.
    /// </summary>
    public static bool IsExactPath(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        var target = http.Features.Get<IHttpRequestFeature>()?.RawTarget ?? "";
        var end = target.IndexOf('?', StringComparison.Ordinal);
        var rawPath = end < 0 ? target : target[..end];
        return string.Equals(rawPath, McpPaths.Authorize, StringComparison.Ordinal)
            && string.Equals(http.Request.Path.Value, McpPaths.Authorize, StringComparison.Ordinal);
    }

    /// <summary>
    /// A 302 that no cache keeps. The Location is written here, not through Results.Redirect, which logs its destination (the handle) at
    /// Information.
    /// </summary>
    public static IResult Found(HttpContext http, string location)
    {
        ArgumentNullException.ThrowIfNull(http);
        http.Response.StatusCode = StatusCodes.Status302Found;
        http.Response.Headers.Location = location;
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.Pragma = "no-cache";
        return Results.Empty;
    }

    public static IResult ConsentError(HttpContext http, McpFeature feature, string code)
    {
        ArgumentNullException.ThrowIfNull(feature);
        return Found(http, QueryHelpers.AddQueryString(feature.ConsentUrl.AbsoluteUri, "error", code));
    }

    internal static async Task TouchAsync(AgentClientStore clients, string applicationId, DateTimeOffset now, ILoggerFactory loggers)
    {
        try
        {
            await clients.TouchAsync(applicationId, now, CancellationToken.None);
        }
        catch (Exception exception) when (exception is System.Data.Common.DbException or InvalidOperationException)
        {
            LogTouchFailed(loggers.CreateLogger("Auth.Server.Agents.AuthorizeEndpoint"), exception.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The client's last use could not be written ({Reason}).")]
    private static partial void LogTouchFailed(ILogger logger, string reason);
}
