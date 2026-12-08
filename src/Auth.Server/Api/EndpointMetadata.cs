using Auth.Server.Sessions;
using Auth.Server.Tenancy;
using Microsoft.OpenApi;

namespace Auth.Server.Api;

/// <summary>The body of every error of the API: <c>{"error":"&lt;code&gt;","docs_url":"&lt;address of the code's section&gt;"}</c>.</summary>
public sealed record ErrorBody(string Error, string DocsUrl);

/// <summary>The <c>400 weak_password</c> body: the password policy rules (spec 0004) the password breaks.</summary>
public sealed record WeakPasswordBody(string Error, IReadOnlyList<string> Rules, string DocsUrl);

/// <summary>The codes an endpoint answers with at a status, so that the OpenAPI description can name them.</summary>
public sealed record ErrorCodesMetadata(int Status, IReadOnlyList<string> Codes);

/// <summary>An endpoint whose 429 is the OAuth-shaped answer of the rate limiter (plan 0023, M5), not the generic one.</summary>
public sealed record OAuthTooManyRequestsMetadata;

/// <summary>The JSON body an endpoint reads, for the OpenAPI description only.</summary>
public sealed record JsonRequestMetadata(Type Body);

/// <summary>A cookie an endpoint reads as its request, for the OpenAPI description only.</summary>
public sealed record CookieRequestMetadata(string Name, string Description);

/// <summary>A query parameter an endpoint reads itself, for the OpenAPI description only.</summary>
public sealed record QueryParameterMetadata(string Name, string Description);

/// <summary>A header an endpoint sets on the response of a status, for the OpenAPI description only.</summary>
public sealed record ResponseHeaderMetadata(int Status, string Name, JsonSchemaType Type, string Description);

public static class EndpointMetadata
{
    /// <summary>The text of every <c>Retry-After</c> header of the description.</summary>
    public const string RetryAfterDescription = "The seconds to wait before the next attempt: the same number as `retry_after_seconds` in the body.";

    /// <summary>
    /// Documents the JSON body the endpoint reads. It is not <c>Accepts</c> on purpose: that would make the routing answer
    /// its own bare <c>415</c> to another content type, and the contract is <c>400 invalid_request</c>, said by the handler.
    /// The <c>415</c> of the contract is another one: <see cref="JsonCharsetGuard"/> answers <c>415 unsupported_media_type</c>
    /// to a JSON body declared with a charset other than UTF-8.
    /// </summary>
    public static RouteHandlerBuilder ReadsJson<T>(this RouteHandlerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.WithMetadata(new JsonRequestMetadata(typeof(T)));
    }

    /// <summary>Documents that the endpoint reads the refresh cookie of ADR 0004 (<see cref="RefreshCookie"/>), not a body.</summary>
    public static RouteHandlerBuilder ReadsRefreshCookie(this RouteHandlerBuilder builder, string description)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.WithMetadata(new CookieRequestMetadata(RefreshCookie.Name, description));
    }

    /// <summary>Documents a cookie the handler reads beside its body (<c>auth_pt</c>, spec 0011).</summary>
    public static RouteHandlerBuilder ReadsCookie(this RouteHandlerBuilder builder, string name, string description)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.WithMetadata(new CookieRequestMetadata(name, description));
    }

    /// <summary>Documents a query parameter the handler reads itself (it binds none).</summary>
    public static RouteHandlerBuilder ReadsQuery(this RouteHandlerBuilder builder, string name, string description)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.WithMetadata(new QueryParameterMetadata(name, description));
    }

    /// <summary>Documents a header the handler sets on the response of <paramref name="status"/> (a <c>Location</c>, a cookie).</summary>
    public static RouteHandlerBuilder SetsHeader(this RouteHandlerBuilder builder, int status, string name, string description)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.WithMetadata(new ResponseHeaderMetadata(status, name, JsonSchemaType.String, description));
    }

    /// <summary>Documents the <c>Set-Cookie</c> of the refresh cookie on the response of <paramref name="status"/>.</summary>
    public static RouteHandlerBuilder SetsRefreshCookie(this RouteHandlerBuilder builder, int status, string description)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.WithMetadata(new ResponseHeaderMetadata(status, "Set-Cookie", JsonSchemaType.String, description));
    }

    /// <summary>Documents an error status of the endpoint and the codes it carries.</summary>
    public static RouteHandlerBuilder ProducesError(this RouteHandlerBuilder builder, int status, params string[] codes)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.Produces<ErrorBody>(status, "application/json").WithMetadata(new ErrorCodesMetadata(status, codes));
    }

    /// <summary>Plan 0023, M12: an OAuth-shaped error answer (<see cref="Agents.OAuthErrorBody"/>, no docs_url), declared for the catalog test.</summary>
    public static RouteHandlerBuilder ProducesOAuthError(this RouteHandlerBuilder builder, int status, params string[] codes)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Produces<Agents.OAuthErrorBody>(status).WithMetadata(new ErrorCodesMetadata(status, codes));
        // A 429 in the OAuth shape is the answer, so the document does not add the generic too_many_requests to it.
        return status == StatusCodes.Status429TooManyRequests ? builder.WithMetadata(new OAuthTooManyRequestsMetadata()) : builder;
    }

    /// <summary>
    /// The <c>400</c> of an endpoint that sets a password: <c>invalid_request</c> and <c>invalid_token</c> as everywhere, and
    /// <c>weak_password</c>, whose body also names the rules the password breaks.
    /// </summary>
    public static RouteHandlerBuilder ProducesPasswordError(this RouteHandlerBuilder builder, params string[] codes)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder
            .Produces<WeakPasswordBody>(StatusCodes.Status400BadRequest, "application/json")
            .WithMetadata(new ErrorCodesMetadata(StatusCodes.Status400BadRequest, codes));
    }

    /// <summary>The <c>429</c> of the lockout or of a mail limit: the lockout body, and the <c>Retry-After</c> header with the same number.</summary>
    public static RouteHandlerBuilder ProducesTooManyAttempts(this RouteHandlerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder
            .Produces<TooManyAttemptsBody>(StatusCodes.Status429TooManyRequests, "application/json")
            .WithMetadata(new ErrorCodesMetadata(StatusCodes.Status429TooManyRequests, [TenancyErrors.TooManyAttempts]))
            .WithMetadata(new ResponseHeaderMetadata(
                StatusCodes.Status429TooManyRequests, "Retry-After", JsonSchemaType.Integer,
                RetryAfterDescription));
    }

    /// <summary>
    /// The <c>503 temporarily_unavailable</c> of a refresh while the database cannot be reached, and its <c>Retry-After</c>
    /// (spec 0008): the cookie is neither cleared nor rotated, and the same cookie works once the database is back.
    /// </summary>
    public static RouteHandlerBuilder ProducesTemporarilyUnavailable(this RouteHandlerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder
            .ProducesError(StatusCodes.Status503ServiceUnavailable, ErrorHandlingMiddleware.TemporarilyUnavailable)
            .WithMetadata(new ResponseHeaderMetadata(
                StatusCodes.Status503ServiceUnavailable, "Retry-After", JsonSchemaType.Integer,
                $"The seconds to wait before refreshing again: {ErrorHandlingMiddleware.RefreshRetryAfterSeconds}. The cookie is neither cleared nor rotated."));
    }

    /// <summary>
    /// The answers every endpoint behind an access token and a permission check can give: a <c>401</c> with an empty
    /// body and a <c>WWW-Authenticate: Bearer</c> challenge, and the two <c>403</c>s of the permission check.
    /// </summary>
    public static RouteHandlerBuilder ProducesGuarded(this RouteHandlerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesError(StatusCodes.Status403Forbidden, TenancyErrors.PermissionsChanged, TenancyErrors.Forbidden);
    }
}
