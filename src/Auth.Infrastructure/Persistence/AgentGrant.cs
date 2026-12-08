namespace Auth.Infrastructure.Persistence;

/// <summary>Spec 0023 → Storage: one person's consent to one client, in one company, for one MCP server.</summary>
public sealed class AgentGrant
{
    public const string ReasonPerson = "person";
    public const string ReasonAdmin = "admin";
    public const string ReasonClientBlocked = "client_blocked";
    public const string ReasonReplaced = "replaced";
    public const string ReasonMembershipEnded = "membership_ended";
    public const string ReasonExpired = "expired";
    public const string ReasonIdle = "idle";
    public const string ReasonEnded = "ended";

    public static readonly string[] Reasons =
        [ReasonPerson, ReasonAdmin, ReasonClientBlocked, ReasonReplaced, ReasonMembershipEnded, ReasonExpired, ReasonIdle, ReasonEnded];

    public required Guid Id { get; init; }

    public required string AuthorizationId { get; init; }

    public required Guid UserId { get; init; }

    public required Guid CompanyId { get; init; }

    public required DateTimeOffset MembershipJoinedAt { get; init; }

    public required string ApplicationId { get; init; }

    public required string Resource { get; init; }

    public required string[] Permissions { get; init; }

    public required string SecurityStamp { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    public required DateTimeOffset RefreshExpiresAt { get; set; }

    public DateTimeOffset? FirstUsedAt { get; set; }

    public DateTimeOffset? LastUsedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public string? RevokedReason { get; set; }
}
