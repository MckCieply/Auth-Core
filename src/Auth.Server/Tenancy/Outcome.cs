using Auth.Server.ApiKeys;

namespace Auth.Server.Tenancy;

/// <summary>The error codes of spec 0005 → Contract, and the status each one is answered with.</summary>
public static class TenancyErrors
{
    public const string InvalidRequest = "invalid_request";
    public const string InvalidToken = "invalid_token";
    public const string WeakPassword = "weak_password";
    public const string UnknownPermission = "unknown_permission";
    public const string Forbidden = "forbidden";
    public const string PermissionsChanged = "permissions_changed";
    public const string PermissionNotHeld = "permission_not_held";
    public const string NotFound = "not_found";
    public const string AlreadyInOrg = "already_in_org";
    public const string AlreadyMember = "already_member";
    public const string InvitePending = "invite_pending";
    public const string LastManager = "last_manager";
    public const string CannotChangeSelf = "cannot_change_self";
    public const string RoleInUse = "role_in_use";
    public const string RoleNameTaken = "role_name_taken";
    public const string TooManyAttempts = "too_many_attempts";
    public const string TooManyRequests = "too_many_requests";
    public const string UnsupportedMediaType = "unsupported_media_type";
    public const string WrongPassword = "wrong_password";
    public const string SignupDisabled = "signup_disabled";
    public const string AlreadyRegistered = "already_registered";

    // Spec 0011.
    public const string InvalidTicket = "invalid_ticket";
    public const string NoEmail = "no_email";
    public const string NoAccount = "no_account";
    public const string AddressMismatch = "address_mismatch";
    public const string ProviderAlreadyLinked = "provider_already_linked";
    public const string PasswordRequired = "password_required";
    public const string ReauthRequired = "reauth_required";
    public const string ReauthFailed = "reauth_failed";
    public const string EmailNotVerified = "email_not_verified";
    public const string NoMembership = "no_membership";

    // Spec 0012.
    public const string SessionRequired = "session_required";
    public const string ConfirmationRequired = "confirmation_required";
    public const string ProviderInUse = "provider_in_use";
    public const string LastLogin = "last_login";
    public const string PasswordNotSet = "password_not_set";

    // Spec 0016: creating another company.
    public const string OrgCreationDisabled = "org_creation_disabled";
    public const string CompanyMember = "company_member";
    public const string CompanyLimitReached = "company_limit_reached";

    // Spec 0023: the approval API's refusal; the OAuth endpoints' codes are in Agents.AgentErrors.
    public const string RequestNotYours = Agents.AgentErrors.RequestNotYours;

    public static int StatusOf(string error) => error switch
    {
        SessionRequired => StatusCodes.Status401Unauthorized,
        InvalidRequest or InvalidToken or WeakPassword or UnknownPermission or InvalidTicket => StatusCodes.Status400BadRequest,
        Forbidden or PermissionsChanged or PermissionNotHeld or WrongPassword or SignupDisabled
            or NoEmail or NoAccount or AddressMismatch or PasswordRequired or ReauthRequired or ReauthFailed or EmailNotVerified or NoMembership
            or ConfirmationRequired or PasswordNotSet or OrgCreationDisabled or CompanyMember or RequestNotYours
            => StatusCodes.Status403Forbidden,
        ApiKeyErrors.InvalidLabel or ApiKeyErrors.InvalidPermissions or ApiKeyErrors.InvalidLifetime => StatusCodes.Status400BadRequest,
        ApiKeyErrors.KeyLimitReached => StatusCodes.Status409Conflict,
        NotFound => StatusCodes.Status404NotFound,
        UnsupportedMediaType => StatusCodes.Status415UnsupportedMediaType,
        AlreadyInOrg or AlreadyMember or InvitePending or LastManager or CannotChangeSelf or RoleInUse or RoleNameTaken or AlreadyRegistered
            or ProviderAlreadyLinked or ProviderInUse or LastLogin or CompanyLimitReached => StatusCodes.Status409Conflict,
        TooManyAttempts or TooManyRequests => StatusCodes.Status429TooManyRequests,
        _ => throw new ArgumentOutOfRangeException(nameof(error), error, "Unknown error code."),
    };
}

/// <summary>
/// What a service did: nothing wrong, or the code of what was refused. The API turns the code into a response and the
/// operator commands print it, so a refusal means the same on both.
/// </summary>
public readonly record struct Outcome(string? Error = null, TimeSpan RetryAfter = default)
{
    public static Outcome Done => default;

    public bool Succeeded => Error is null;

    public static Outcome Fail(string error) => new(error);

    /// <summary>Over the mail limit: refused, and when it would not be.</summary>
    public static Outcome Limited(TimeSpan retryAfter) => new(TenancyErrors.TooManyAttempts, retryAfter);

    public static Outcome<T> Ok<T>(T value) => new(value);

    public static Outcome<T> Fail<T>(string error) => new(default, error);
}

/// <summary>An <see cref="Outcome"/> that carries a value when it succeeded.</summary>
public readonly record struct Outcome<T>(T? Value, string? Error = null, TimeSpan RetryAfter = default)
{
    public bool Succeeded => Error is null;

    public Outcome Without => new(Error, RetryAfter);
}
