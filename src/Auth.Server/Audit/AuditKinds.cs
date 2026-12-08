namespace Auth.Server.Audit;

/// <summary>The kinds of the audit log (specs 0008 to 0012 → Audit log). The names are the contract's; the runbook queries them.</summary>
public static class AuditKinds
{
    public const string LoginSucceeded = "login.succeeded";
    public const string LoginFailed = "login.failed";
    public const string LoginLocked = "login.locked";
    public const string Logout = "logout";
    public const string RefreshReuseDetected = "refresh.reuse_detected";
    public const string PasswordResetRequested = "password.reset_requested";
    public const string PasswordReset = "password.reset";
    public const string EmailVerified = "email.verified";
    public const string InviteSent = "invite.sent";
    public const string InviteResent = "invite.resent";
    public const string InviteAccepted = "invite.accepted";
    public const string InviteCancelled = "invite.cancelled";
    public const string MemberRemoved = "member.removed";
    public const string MemberRoleChanged = "member.role_changed";
    public const string RoleCreated = "role.created";
    public const string RoleUpdated = "role.updated";
    public const string RoleDeleted = "role.deleted";
    public const string OrgCreated = "org.created";
    public const string OrgRenamed = "org.renamed";
    public const string OrgDeleted = "org.deleted";
    public const string OrgDeleteRefused = "org.delete_refused";
    public const string RateLimitHit = "rate_limit.hit";
    public const string SignupRequested = "signup.requested";
    public const string SignupCompleted = "signup.completed";
    public const string AccountDeleted = "account.deleted";
    public const string AccountDeleteRefused = "account.delete_refused";
    public const string ProviderLinked = "provider.linked";
    public const string ProviderReauthenticated = "provider.reauthenticated";
    public const string OrgSwitched = "org.switched";

    // Spec 0012 → Audit events.
    public const string AccountConfirmed = "account.confirmed";
    public const string AccountConfirmRefused = "account.confirm_refused";
    public const string ProviderUnlinked = "provider.unlinked";
    public const string PasswordChanged = "password.changed";

    // Spec 0020 → Audit events.
    public const string ApiKeyCreated = "api_key.created";
    public const string ApiKeyRevoked = "api_key.revoked";
    public const string ApiKeyExpired = "api_key.expired";
    public const string ApiKeyVerificationRefused = "api_key.verification_refused";

    // Spec 0023 → Audit events.
    public const string AgentClientAdded = "agent_client.added";
    public const string AgentClientBlocked = "agent_client.blocked";
    public const string AgentClientUnblocked = "agent_client.unblocked";
    public const string AgentConsentGranted = "agent.consent_granted";
    public const string AgentConsentDenied = "agent.consent_denied";
    public const string AgentGrantRevoked = "agent.grant_revoked";

    public static IReadOnlyList<string> All { get; } =
    [
        LoginSucceeded, LoginFailed, LoginLocked, Logout, RefreshReuseDetected,
        PasswordResetRequested, PasswordReset, EmailVerified,
        InviteSent, InviteResent, InviteAccepted, InviteCancelled,
        MemberRemoved, MemberRoleChanged, RoleCreated, RoleUpdated, RoleDeleted,
        OrgCreated, OrgRenamed, OrgDeleted, OrgDeleteRefused, RateLimitHit,
        SignupRequested, SignupCompleted,
        AccountDeleted, AccountDeleteRefused,
        ProviderLinked, ProviderReauthenticated,
        AccountConfirmed, AccountConfirmRefused, ProviderUnlinked, PasswordChanged,
        OrgSwitched,
        ApiKeyCreated, ApiKeyRevoked, ApiKeyExpired, ApiKeyVerificationRefused,
        AgentClientAdded, AgentClientBlocked, AgentClientUnblocked, AgentConsentGranted, AgentConsentDenied, AgentGrantRevoked,
    ];
}
