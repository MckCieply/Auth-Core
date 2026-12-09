using System.Text.Json;
using Auth.Server.Agents;
using Auth.Server.Api;
using Auth.Server.Login;
using Auth.Server.Tokens;
using Microsoft.AspNetCore;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Auth.Server.Sessions;

/// <summary>
/// Moves the refresh token of a successful token response out of the body and into the <c>auth_rt</c> cookie. The
/// refresh token never reaches a response body (spec 0002, criterion 8). On <c>/auth/refresh</c> and <c>/auth/switch</c> (the session
/// paths, <see cref="SessionPaths.IsSessionPath"/>) it also writes the response itself: <c>{"access_token"}</c> on success; on failure one uniform <c>401 {"error":"invalid_grant"}</c>, except
/// that a <c>server_error</c> (the service could not do its work, which is not the client's doing) is
/// <c>503 {"error":"temporarily_unavailable"}</c> with <c>Retry-After: 5</c>, so that the person stays signed in.
/// </summary>
public sealed class SessionResponseHandler : IOpenIddictServerHandler<OpenIddictServerEvents.ApplyTokenResponseContext>
{
    /// <summary>
    /// Before <see cref="LoginResponseShaper"/>, which rebuilds the body and would drop the refresh token before
    /// this handler could read it.
    /// </summary>
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ApplyTokenResponseContext>()
            .AddFilter<OpenIddictServerAspNetCoreHandlerFilters.RequireHttpRequest>()
            .UseSingletonHandler<SessionResponseHandler>()
            .SetOrder(LoginResponseShaper.Descriptor.Order - 100)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    /// <inheritdoc />
    public async ValueTask HandleAsync(OpenIddictServerEvents.ApplyTokenResponseContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var http = context.Transaction.GetHttpRequest()?.HttpContext
            ?? throw new InvalidOperationException("The token endpoint was reached without an ASP.NET Core request.");

        // Spec 0023: the token path of the agents answers as OpenIddict does: no cookie, no compact answer.
        if (McpPaths.IsToken(http.Request.Path))
        {
            return;
        }

        var isSession = SessionPaths.IsSessionPath(http.Request.Path);

        if (!string.IsNullOrEmpty(context.Response.Error))
        {
            // A refresh that failed for a reason that is not the client's (OpenIddict says server_error) is a 503, and the person
            // stays signed in: the cookie is neither cleared nor rotated (spec 0008 → POST /auth/refresh during an outage).
            if (isSession && string.Equals(context.Response.Error, Errors.ServerError, StringComparison.Ordinal))
            {
                http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                http.Response.Headers.RetryAfter = ErrorHandlingMiddleware.RefreshRetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                await WriteCompactAsync(http.Response, new OpenIddictResponse { Error = ErrorHandlingMiddleware.TemporarilyUnavailable }, context);
            }
            // invalid_request is a malformed request (a wrong method on either path, a body the switch cannot use): answered like login's 400
            // by OpenIddict's own writer. Every other error on these paths is a refresh failure and gets the one uniform answer (spec 0002,
            // criterion 7).
            else if (isSession && !string.Equals(context.Response.Error, Errors.InvalidRequest, StringComparison.Ordinal))
            {
                http.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await WriteCompactAsync(http.Response, new OpenIddictResponse { Error = Errors.InvalidGrant }, context);
            }

            return;
        }

        // Fail closed: a session without its cookie must not be handed out.
        var refreshToken = context.Response.RefreshToken
            ?? throw new InvalidOperationException("A successful token response has no refresh token.");

        var lifetime = http.Items[RefreshCookie.LifetimeItemKey] as TimeSpan?
            ?? throw new InvalidOperationException("The endpoint did not record the refresh token lifetime.");

        // Checked before the cookie is written, so a response about to fail never carries a Set-Cookie.
        var accessToken = context.Response.AccessToken;
        if (isSession && accessToken is null)
        {
            throw new InvalidOperationException("A successful token response has no access token.");
        }

        RefreshCookie.Append(http.Response, refreshToken, lifetime);
        context.Response.RefreshToken = null;

        if (isSession)
        {
            // Replace, rather than remove one by one: whatever else OpenIddict adds must not leak into the contract.
            await WriteCompactAsync(http.Response, new OpenIddictResponse { AccessToken = accessToken }, context);
        }
    }

    /// <summary>
    /// Writes the refresh response itself, because OpenIddict's JSON writer indents its output and the contract is
    /// the compact <c>{"access_token":"…"}</c> / <c>{"error":"invalid_grant"}</c> / <c>{"error":"temporarily_unavailable"}</c>
    /// (the last with its <c>Retry-After</c>, set by the caller). It sets the same headers as that writer and, like it,
    /// marks the request handled so nothing writes to the response a second time.
    /// </summary>
    private static async ValueTask WriteCompactAsync(
        HttpResponse response, OpenIddictResponse body, OpenIddictServerEvents.ApplyTokenResponseContext context)
    {
        response.Headers.CacheControl = "no-store";
        response.Headers.Pragma = "no-cache";
        response.ContentType = "application/json;charset=UTF-8";

        if (ErrorCatalog.TryGetDocsUrl(body.Error, out var url))
        {
            body[DocsUrlResponseHandler.Parameter] = url;   // this writer ends the request, so the docs_url handler never sees it
        }

        await JsonSerializer.SerializeAsync(response.Body, body, cancellationToken: context.CancellationToken);
        context.HandleRequest();
    }
}
