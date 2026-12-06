namespace Auth.Server.ApiKeys;

/// <summary>
/// The error codes of spec 0020. The CLI prints the first four; the verification endpoint answers the last two. <c>not_found</c>,
/// <c>invalid_request</c> and <c>too_many_requests</c> are the existing codes of <see cref="Tenancy.TenancyErrors"/>.
/// </summary>
public static class ApiKeyErrors
{
    public const string ApiKeysDisabled = "api_keys_disabled";
    public const string InvalidLabel = "invalid_label";
    public const string InvalidPermissions = "invalid_permissions";
    public const string InvalidLifetime = "invalid_lifetime";
    public const string ApiKeysUnavailable = "api_keys_unavailable";
    public const string InvalidVerifier = "invalid_verifier";

    /// <summary>Spec 0021: the company holds <see cref="OrgKeyService.ActiveLimit"/> active keys.</summary>
    public const string KeyLimitReached = "key_limit_reached";
}
