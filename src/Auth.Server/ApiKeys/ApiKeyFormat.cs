using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Auth.Server.ApiKeys;

/// <summary>A key as the CLI prints it once: its id (not secret) and the whole key.</summary>
public sealed record IssuedKey(string Id, string Key);

/// <summary>
/// The shape of an API key (spec 0020 → The key): <c>authcore_&lt;id&gt;_&lt;secret&gt;</c>, 69 characters. The id is 16 characters of
/// <c>a-z0-9</c> (about 82 bits), the secret 43 of <c>A-Za-z0-9</c> (256 bits), both from the system's cryptographic source.
/// </summary>
public static class ApiKeyFormat
{
    public const string Prefix = "authcore_";
    public const int IdLength = 16;
    public const int SecretLength = 43;
    public const int Length = 69;   // 9 + 16 + 1 + 43

    public const string IdAlphabet = "abcdefghijklmnopqrstuvwxyz0123456789";
    public const string SecretAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    /// <summary>An id no key can have (16 underscores): a malformed key is looked up by it, so it costs what an unknown id costs.</summary>
    public const string ImpossibleId = "________________";

    private static readonly SearchValues<char> IdChars = SearchValues.Create(IdAlphabet);

    private const int SeparatorIndex = 25;   // Prefix.Length + IdLength

    private static readonly byte[] Dummy = SHA256.HashData("auth-core api key: no key has this hash"u8);

    /// <summary>The hash compared when no row matched, so that an unknown id does the work of a wrong secret.</summary>
    public static ReadOnlySpan<byte> DummyHash => Dummy;

    public static IssuedKey NewKey()
    {
        var id = RandomNumberGenerator.GetString(IdAlphabet, IdLength);
        var secret = RandomNumberGenerator.GetString(SecretAlphabet, SecretLength);
        return new IssuedKey(id, Prefix + id + "_" + secret);
    }

    /// <summary>Whether <paramref name="id"/> has the shape of a key id: <see cref="IdLength"/> characters of <see cref="IdAlphabet"/>.</summary>
    public static bool IsId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return id.Length == IdLength && id.AsSpan().IndexOfAnyExcept(IdChars) < 0;
    }

    /// <summary>Whether <paramref name="text"/> is exactly a key; its id when it is. Nothing is trimmed.</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out string? id)
    {
        id = null;
        if (text is not { Length: Length } || !text.StartsWith(Prefix, StringComparison.Ordinal) || text[SeparatorIndex] != '_')
        {
            return false;
        }

        for (var i = Prefix.Length; i < SeparatorIndex; i++)
        {
            if (!char.IsAsciiLetterLower(text[i]) && !char.IsAsciiDigit(text[i]))
            {
                return false;
            }
        }

        for (var i = SeparatorIndex + 1; i < Length; i++)
        {
            if (!char.IsAsciiLetterOrDigit(text[i]))
            {
                return false;
            }
        }

        id = text.Substring(Prefix.Length, IdLength);
        return true;
    }

    /// <summary>The SHA-256 of the whole key as UTF-8: what the table keeps.</summary>
    public static byte[] Hash(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        return SHA256.HashData(Encoding.UTF8.GetBytes(key));
    }

    /// <summary>ISO 8601 UTC with <c>Z</c>, to the second: the CLI's <c>expires</c>, the answer's <c>expires_at</c>, the audit's.</summary>
    public static string Timestamp(DateTimeOffset time) =>
        time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
