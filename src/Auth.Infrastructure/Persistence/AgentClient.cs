namespace Auth.Infrastructure.Persistence;

/// <summary>
/// Spec 0023 → Storage: what Auth-Core knows of an agent's client beside its OpenIddict application. Gone with the application.
/// </summary>
public sealed class AgentClient
{
    public const string MetadataDocument = "metadata_document";
    public const string Dynamic = "dynamic";
    public const string Operator = "operator";

    /// <summary>The width of <see cref="Name"/>; the registration's name rule (Task 7) uses the same constant.</summary>
    public const int NameMaxLength = 100;

    public required string ApplicationId { get; init; }

    public required string ClientId { get; init; }

    public required string Method { get; init; }

    public required string Name { get; set; }

    public string? ClientUri { get; set; }

    /// <summary>The /32 or /64 prefix that registered or first named the client; null once a grant of it is redeemed, and for operator clients.</summary>
    public string? RegisteredFrom { get; set; }

    /// <summary>The registration, or for a metadata-document client the last fetch of its document (Task 10); the pruner's hour runs from it.</summary>
    public required DateTimeOffset RegisteredAt { get; set; }

    public DateTimeOffset? MetadataExpiresAt { get; set; }

    public DateTimeOffset? LastUsedAt { get; set; }

    public DateTimeOffset? BlockedAt { get; set; }
}
