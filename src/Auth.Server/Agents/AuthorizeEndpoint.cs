using Auth.Infrastructure.Persistence;
using Auth.Server.Email;
using Auth.Server.Tenancy;
using Microsoft.AspNetCore.WebUtilities;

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

        var query = http.Request.Query;
        if (query.ContainsKey(AuthorizeParameters.Approval))
        {
            // Task 14 replaces this line with the second arrival.
            return ConsentError(http, feature, AgentErrors.InvalidRequest);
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

    /// <summary>A 302 that no cache keeps.</summary>
    public static IResult Found(HttpContext http, string location)
    {
        ArgumentNullException.ThrowIfNull(http);
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.Pragma = "no-cache";
        return Results.Redirect(location);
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
