namespace Auth.Infrastructure.Persistence;

/// <summary>
/// Spec 0023 → Authorization endpoint, step 2: a checked authorization request waiting for the person's decision. Holds hashes only.
/// </summary>
public sealed class PendingAgentRequest
{
    public const string Approved = "approved";
    public const string Denied = "denied";

    public required Guid Id { get; init; }

    public required byte[] HandleHash { get; init; }

    public required byte[] BindingHash { get; init; }

    public required string CookieLabel { get; init; }

    public required string ApplicationId { get; init; }

    /// <summary>The checked OAuth parameters, as a JSON object of strings (<c>jsonb</c>).</summary>
    public required string Parameters { get; init; }

    public required string Resource { get; init; }

    public required string[] RequestedPermissions { get; init; }

    public Guid? UserId { get; set; }

    public string? Decision { get; set; }

    public Guid? CompanyId { get; set; }

    public string[]? ApprovedPermissions { get; set; }

    public byte[]? TicketHash { get; set; }

    public DateTimeOffset? TicketExpiresAt { get; set; }

    public DateTimeOffset? ConsumedAt { get; set; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }
}
