using System.Collections.Frozen;
using Auth.Server.Agents;
using Auth.Server.ApiKeys;
using Auth.Server.Login;
using Auth.Server.Providers;
using Auth.Server.Tenancy;

namespace Auth.Server.Api;

/// <summary>
/// Every code Auth-Core writes in a JSON error body or in the provider callback's fragment, with the statuses it is written at (spec 0022,
/// B2). <c>docs_url</c> links the code's section of the error page. ErrorCatalogTests holds this list to the code, ErrorDocsTests to the page.
/// A new code must be a constant in one of the types ErrorCatalogTests reflects over (or be declared with <c>ProducesError</c>), or that test
/// cannot see it.
///
/// <c>server_error</c> is not here: no JSON body carries it. GitHubReader rejects with it inside OpenIddict's client and the callback answers
/// <c>provider_error</c>; on the refresh and switch paths SessionResponseHandler turns it into <c>503 temporarily_unavailable</c>; no handler of ours
/// rejects a token request with it.
/// </summary>
public static class ErrorCatalog
{
    public const string DocsBase = "https://mckcieply.github.io/Auth-Core/developers/errors/";

    private static readonly int[] None = [];

    public static IReadOnlyDictionary<string, IReadOnlyList<int>> Codes { get; } = new Dictionary<string, IReadOnlyList<int>>(StringComparer.Ordinal)
    {
        // Collection-initializer entries call Add, so a duplicate key throws at startup instead of overwriting.
        // 400
        { TenancyErrors.InvalidRequest, new[] { 400, 413 } },   // 413 and 400: a request Kestrel rejected while a body was read (ErrorHandlingMiddleware, pinned by ErrorHandlingMiddlewareTests); the writer passes the server's own status through
        { TenancyErrors.InvalidToken, new[] { 400 } },
        { TenancyErrors.WeakPassword, new[] { 400 } },
        { TenancyErrors.UnknownPermission, new[] { 400 } },
        { TenancyErrors.InvalidTicket, new[] { 400 } },
        { AgentErrors.InvalidRedirectUri, new[] { 400 } },   // spec 0023: answered by the OAuth endpoints in the OAuth shape, without docs_url
        { AgentErrors.InvalidClientMetadata, new[] { 400 } },
        { ApiKeyErrors.InvalidLabel, new[] { 400 } },
        { ApiKeyErrors.InvalidPermissions, new[] { 400 } },
        { ApiKeyErrors.InvalidLifetime, new[] { 400 } },
        { "invalid_grant", new[] { 401 } },   // the uniform refresh and switch answer (SessionResponseHandler); a refresh grant sent to the login or provider endpoints gets invalid_request (InvalidGrantProbeTests)
        // 401
        { TenancyErrors.SessionRequired, new[] { 401 } },
        { LoginEndpoint.InvalidCredentialsError, new[] { 401 } },
        { ApiKeyErrors.InvalidVerifier, new[] { 401 } },
        // 403
        { TenancyErrors.Forbidden, new[] { 403 } },
        { TenancyErrors.PermissionsChanged, new[] { 403 } },
        { TenancyErrors.PermissionNotHeld, new[] { 403 } },
        { TenancyErrors.WrongPassword, new[] { 403 } },
        { TenancyErrors.SignupDisabled, new[] { 403 } },
        { TenancyErrors.NoEmail, new[] { 403 } },
        { TenancyErrors.NoAccount, new[] { 403 } },
        { TenancyErrors.AddressMismatch, new[] { 403 } },
        { TenancyErrors.PasswordRequired, new[] { 403 } },
        { TenancyErrors.ReauthRequired, new[] { 403 } },
        { TenancyErrors.ReauthFailed, new[] { 403 } },
        { TenancyErrors.EmailNotVerified, new[] { 403 } },
        { TenancyErrors.NoMembership, new[] { 403 } },
        { TenancyErrors.ConfirmationRequired, new[] { 403 } },
        { TenancyErrors.PasswordNotSet, new[] { 403 } },
        { TenancyErrors.OrgCreationDisabled, new[] { 403 } },
        { TenancyErrors.CompanyMember, new[] { 403 } },
        { TenancyErrors.RequestNotYours, new[] { 403 } },
        // 404, 409, 415, 429
        { TenancyErrors.NotFound, new[] { 404 } },
        { TenancyErrors.AlreadyInOrg, new[] { 409 } },
        { TenancyErrors.AlreadyMember, new[] { 409 } },
        { TenancyErrors.InvitePending, new[] { 409 } },
        { TenancyErrors.LastManager, new[] { 409 } },
        { TenancyErrors.CannotChangeSelf, new[] { 409 } },
        { TenancyErrors.RoleInUse, new[] { 409 } },
        { TenancyErrors.RoleNameTaken, new[] { 409 } },
        { TenancyErrors.AlreadyRegistered, new[] { 409 } },
        { TenancyErrors.ProviderAlreadyLinked, new[] { 409 } },
        { TenancyErrors.ProviderInUse, new[] { 409 } },
        { TenancyErrors.LastLogin, new[] { 409 } },
        { TenancyErrors.CompanyLimitReached, new[] { 409 } },
        { ApiKeyErrors.KeyLimitReached, new[] { 409 } },
        { TenancyErrors.UnsupportedMediaType, new[] { 415 } },
        { TenancyErrors.TooManyAttempts, new[] { 429 } },
        { TenancyErrors.TooManyRequests, new[] { 429 } },
        // 5xx
        { ErrorHandlingMiddleware.InternalError, new[] { 500 } },
        { ErrorHandlingMiddleware.TemporarilyUnavailable, new[] { 503 } },
        { ApiKeyErrors.ApiKeysUnavailable, new[] { 503 } },
        // The provider callback's fragment: no status, no body.
        { ProviderCallbackErrors.Cancelled, None },
        { ProviderCallbackErrors.InvalidState, None },
        { ProviderCallbackErrors.ProviderUnavailable, None },
        { ProviderCallbackErrors.ProviderError, None },
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Codes only the operator CLI prints; no HTTP answer carries them and the page has no section for them.</summary>
    public static IReadOnlySet<string> CliOnly { get; } = new[] { ApiKeyErrors.ApiKeysDisabled, AgentErrors.LoopbackHost, AgentErrors.SingleLabelHost }.ToFrozenSet(StringComparer.Ordinal);

    public static string DocsUrl(string code) => DocsBase + "#" + code;

    /// <summary>The address for a catalog code; false for any other code, which then gets no <c>docs_url</c> (B1).</summary>
    public static bool TryGetDocsUrl(string? code, out string url)
    {
        if (code is not null && Codes.ContainsKey(code))
        {
            url = DocsUrl(code);
            return true;
        }

        url = "";
        return false;
    }
}
