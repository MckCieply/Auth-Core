using System.Globalization;
using System.Text.Json;
using Microsoft.Net.Http.Headers;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → General rules: the OAuth endpoints answer <c>{"error","error_description"}</c>, the shape MCP clients parse, with no
/// <c>docs_url</c> (spec 0022, B1) and never cached.
/// </summary>
public static class OAuthResults
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public static IResult Error(int status, string code, string description) => new OAuthJson(status, new OAuthErrorBody(code, description), null);

    public static IResult Unavailable() => new OAuthJson(
        StatusCodes.Status503ServiceUnavailable,
        new OAuthErrorBody(AgentErrors.TemporarilyUnavailable, "Too many unused clients. Try again later."),
        3600);

    /// <summary>Plan 0023, M5: the rate limiter's answer on the OAuth paths.</summary>
    public static IResult TooManyRequests(int seconds) => new OAuthJson(
        StatusCodes.Status429TooManyRequests,
        new OAuthErrorBody("too_many_attempts", "Too many requests. Retry after the number of seconds in Retry-After."),
        Math.Max(1, seconds));

    public static IResult Json(int status, object body) => new OAuthJson(status, body, null);

    private sealed class OAuthJson(int status, object body, int? retryAfter) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);

            httpContext.Response.StatusCode = status;
            httpContext.Response.Headers[HeaderNames.CacheControl] = "no-store";
            httpContext.Response.Headers[HeaderNames.Pragma] = "no-cache";
            if (retryAfter is { } seconds)
            {
                httpContext.Response.Headers[HeaderNames.RetryAfter] = seconds.ToString(CultureInfo.InvariantCulture);
            }

            httpContext.Response.ContentType = "application/json; charset=utf-8";
            await JsonSerializer.SerializeAsync(httpContext.Response.Body, body, body.GetType(), JsonOptions, httpContext.RequestAborted);
        }
    }
}

/// <summary>The OAuth error body (RFC 6749 §5.2, RFC 7591 §3.2.2).</summary>
public sealed record OAuthErrorBody(string Error, string ErrorDescription);
