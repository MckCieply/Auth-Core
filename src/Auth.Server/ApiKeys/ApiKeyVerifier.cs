using System.Security.Cryptography;

namespace Auth.Server.ApiKeys;

/// <summary>The values of <c>details.reason</c> of <c>api_key.verification_refused</c>. The caller never sees them.</summary>
public static class RefusalReasons
{
    public const string Malformed = "malformed";
    public const string Unknown = "unknown";
    public const string WrongSecret = "wrong_secret";
    public const string Revoked = "revoked";
    public const string Expired = "expired";
    public const string InvalidVerifier = "invalid_verifier";
}

/// <summary>A verification's result: the key when its id matched a row, and the reason of a refusal (none: active).</summary>
public sealed record KeyVerdict(StoredKey? Key, string? Reason)
{
    public bool Active => Reason is null;
}

/// <summary>
/// Spec 0020 → verify step 7. Every key, a malformed one included, costs one lookup by id and one fixed-time comparison of SHA-256 hashes:
/// against the row's hash, or against <see cref="ApiKeyFormat.DummyHash"/> when there is no row, so that the reasons take about the same time.
/// </summary>
public sealed class ApiKeyVerifier(IApiKeyStore store, TimeProvider clock)
{
    /// <summary>A key whose expiry is this close or past is expired: an answer can never be reused past the expiry.</summary>
    public static readonly TimeSpan ExpiryMargin = TimeSpan.FromSeconds(1);

    public async Task<KeyVerdict> VerifyAsync(string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);

        var wellFormed = ApiKeyFormat.TryParse(key, out var id);
        var stored = await store.FindAsync(wellFormed ? id! : ApiKeyFormat.ImpossibleId, cancellationToken);
        var presented = ApiKeyFormat.Hash(key);
        bool matches;
        if (stored is null)
        {
            // The same work as a real comparison; the result does not matter.
            _ = CryptographicOperations.FixedTimeEquals(presented, ApiKeyFormat.DummyHash);
            matches = false;
        }
        else
        {
            matches = CryptographicOperations.FixedTimeEquals(presented, stored.SecretHash);
        }

        if (!wellFormed)
        {
            return new KeyVerdict(null, RefusalReasons.Malformed);
        }

        if (stored is null)
        {
            return new KeyVerdict(null, RefusalReasons.Unknown);
        }

        if (!matches)
        {
            return new KeyVerdict(stored, RefusalReasons.WrongSecret);
        }

        if (stored.RevokedAt is not null)
        {
            return new KeyVerdict(stored, RefusalReasons.Revoked);
        }

        return stored.ExpiresAt - clock.GetUtcNow() <= ExpiryMargin
            ? new KeyVerdict(stored, RefusalReasons.Expired)
            : new KeyVerdict(stored, null);
    }
}
