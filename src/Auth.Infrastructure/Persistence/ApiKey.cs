namespace Auth.Infrastructure.Persistence;

/// <summary>
/// An API key of a company (spec 0020 → Storage). The key itself is never stored: <see cref="SecretHash"/> is the SHA-256 of the whole
/// key, which a 256-bit random secret needs no slower hash for. Rows stay after expiry or revocation and go with their company.
/// </summary>
public sealed class ApiKey
{
    /// <summary>The key id: 16 characters of <c>a-z0-9</c>, not secret.</summary>
    public required string Id { get; init; }

    public required Guid CompanyId { get; init; }

    /// <summary>The operator's label, under the company-name rule of spec 0005.</summary>
    public required string Label { get; init; }

    /// <summary>The granted permissions in the operator's order; what they grant today is filtered by the manifest's catalog.</summary>
    public required string[] Permissions { get; init; }

    public required byte[] SecretHash { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>When the expiry recorder wrote <c>api_key.expired</c>; null until then.</summary>
    public DateTimeOffset? ExpiryRecordedAt { get; set; }
}
