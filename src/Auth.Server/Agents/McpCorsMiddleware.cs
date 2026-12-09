namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → CORS on the public OAuth endpoints (Decision 20): <c>*</c> on the five paths, never credentials. A preflight is answered here,
/// before OpenIddict claims the path; for the other methods the headers are added when the answer starts, so a 429 and every OAuth error
/// carry them. Off: does nothing. Placed after UseClientAddress and before RateLimitMiddleware.
/// </summary>
public sealed class McpCorsMiddleware(RequestDelegate next, McpFeature feature)
{
    private readonly bool _on = feature.Enabled;
    private readonly bool _dynamic = feature.Enabled && feature.Option.DynamicRegistration;

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var path = context.Request.Path;
        if (!_on || !McpPaths.IsCors(path) || (!_dynamic && IsRegister(path)))
        {
            return next(context);
        }

        if (HttpMethods.IsOptions(context.Request.Method))
        {
            Apply(context.Response.Headers);
            context.Response.Headers.AccessControlAllowMethods = "GET, POST";
            context.Response.Headers.AccessControlAllowHeaders = "Content-Type";
            context.Response.Headers.AccessControlMaxAge = "600";
            context.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        }

        context.Response.OnStarting(() =>
        {
            Apply(context.Response.Headers);
            return Task.CompletedTask;
        });
        return next(context);
    }

    // The register path with or without a trailing slash: with dynamic registration off both are unmapped.
    private static bool IsRegister(PathString path) =>
        path.Equals(McpPaths.Register, StringComparison.OrdinalIgnoreCase)
        || path.Equals(McpPaths.Register + "/", StringComparison.OrdinalIgnoreCase);

    private static void Apply(IHeaderDictionary headers)
    {
        headers.AccessControlAllowOrigin = "*";
        headers.AccessControlExposeHeaders = "WWW-Authenticate, Retry-After";
    }
}
