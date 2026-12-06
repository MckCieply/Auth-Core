namespace Auth.Infrastructure.Persistence;

/// <summary>
/// An API key of a company (spec 0020 → Storage). The key itself is never stored: <see cref="SecretHash"/> is the SHA-256 of the whole
/// key, which a 256-bit random secret needs no slower hash for. Rows stay after expiry or revocation and go with their company.
/// </summary>
public sealed class ApiKey
{
    /// <summary>A key made by the operator's <c>create-key</c> (spec 0020).</summary>
    public const string ViaCli = "cli";

    /// <summary>A key made by a company's key manager through <c>POST /auth/org/keys</c> (spec 0021).</summary>
    public const string ViaApi = "api";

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

    /// <summary>The member who made the key through the API (spec 0021); <see langword="null"/> for the operator, and after the account's
    /// deletion. Display only: a key's rights never depend on its maker (Decision 15).</summary>
    public Guid? CreatedBy { get; init; }

    /// <summary><see cref="ViaCli"/> or <see cref="ViaApi"/>.</summary>
    public required string CreatedVia { get; init; }

    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>When the expiry recorder wrote <c>api_key.expired</c>; null until then.</summary>
    public DateTimeOffset? ExpiryRecordedAt { get; set; }
}
