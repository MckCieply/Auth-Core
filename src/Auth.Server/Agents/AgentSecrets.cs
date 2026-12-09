using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Storage: handles, bindings and tickets are 32 random bytes, base64url. Only their SHA-256 is stored, as ApiKey.SecretHash is.
/// A row is found by the hash of the value given (a unique index), and a stored hash is compared with a given value in constant time.
/// </summary>
public static class AgentSecrets
{
    public const int LabelLength = 8;
    private const string LabelAlphabet = "abcdefghijklmnopqrstuvwxyz0123456789";

    public static string New() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static byte[] Hash(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return SHA256.HashData(Encoding.UTF8.GetBytes(value));
    }

    public static bool Matches(string? value, byte[]? hash) =>
        value is not null && hash is not null && CryptographicOperations.FixedTimeEquals(Hash(value), hash);

    public static string NewLabel() => RandomNumberGenerator.GetString(LabelAlphabet, LabelLength);

    public static bool IsLabel(string label) =>
        label is { Length: LabelLength } && label.All(c => LabelAlphabet.Contains(c, StringComparison.Ordinal));
}
