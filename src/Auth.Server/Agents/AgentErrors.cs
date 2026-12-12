namespace Auth.Server.Agents;

/// <summary>Spec 0023: the error codes of the OAuth endpoints, and of the approval API's own refusal.</summary>
public static class AgentErrors
{
    public const string InvalidClient = "invalid_client";
    public const string InvalidRedirectUri = "invalid_redirect_uri";
    public const string InvalidClientMetadata = "invalid_client_metadata";
    public const string TemporarilyUnavailable = "temporarily_unavailable";
    public const string InvalidTarget = "invalid_target";
    public const string InvalidScope = "invalid_scope";
    public const string UnsupportedResponseType = "unsupported_response_type";
    public const string LoginRequired = "login_required";
    public const string AccessDenied = "access_denied";
    public const string InvalidRequest = "invalid_request";
    public const string InvalidGrant = "invalid_grant";
    public const string UnsupportedGrantType = "unsupported_grant_type";

    /// <summary>The approval API: the binding cookie is missing or wrong, or the request is bound to another account (403).</summary>
    public const string RequestNotYours = "request_not_yours";

    /// <summary>The operator's block-client --host refuses a loopback host (spec 0023, Operator commands). Printed by the CLI only.</summary>
    public const string LoopbackHost = "loopback_host";

    /// <summary>The operator's block-client --host refuses a host of one label, which would cover every name under it (A10). Printed by the CLI only.</summary>
    public const string SingleLabelHost = "single_label_host";
}
