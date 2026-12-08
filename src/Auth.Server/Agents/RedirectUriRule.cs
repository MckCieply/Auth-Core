using System.Diagnostics.CodeAnalysis;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 \→ Redirect URI rule and Matching (Decision 23). Both sides are parsed with <see cref="Uri.TryCreate(string?, UriKind, out Uri?)"/>
/// and refused unless the text is in the plain form the rule allows (lower-case scheme, no user info, no zone, no fragment, no dot segment, no trailing dot on the host,
/// printable ASCII). An https URI is then compared character for character; a loopback http URI by scheme, host, path and query, with the
/// port ignored. Nothing is normalized or decoded, so a text a browser would read otherwise never matches.
/// </summary>
public static class RedirectUriRule
{
    public const int MaxLength = 2000;
    public const int MaxCount = 5;

    // Spec 0023's Redirect URI rule allows "localhost" beside the two literals. RFC 8252 section 8.3 recommends the literals, because a
    // name can resolve elsewhere; the spec keeps "localhost" for local agents that use it. The host is never interchangeable: "localhost"
    // matches only "localhost".
    private static readonly string[] LoopbackHosts = ["127.0.0.1", "[::1]", "localhost"];

    /// <summary>The structural checks every redirect URI from outside passes before any other use; <paramref name="parsed"/> is the parsed form.</summary>
    public static bool TryParse(string? uri, [NotNullWhen(true)] out Uri? parsed)
    {
        parsed = null;
        if (string.IsNullOrEmpty(uri) || uri.Length > MaxLength || uri.Any(c => c <= ' ' || c > '~')
            || uri.Contains('#', StringComparison.Ordinal) || uri.Contains('\\', StringComparison.Ordinal))
        {
            return false;
        }

        if (!uri.StartsWith("https://", StringComparison.Ordinal) && !uri.StartsWith("http://", StringComparison.Ordinal))
        {
            return false;
        }

        var authority = Authority(uri);
        if (authority.Length == 0 || authority.Contains('@', StringComparison.Ordinal) || authority.Contains('%', StringComparison.Ordinal)
            || !Uri.TryCreate(uri, UriKind.Absolute, out var candidate) || candidate.UserInfo.Length > 0 || candidate.Host.Length == 0 || candidate.Host.EndsWith('.')
            || !authority.StartsWith(candidate.Host, StringComparison.Ordinal) || HasDotSegment(Rest(uri)))
        {
            return false;
        }

        parsed = candidate;
        return true;
    }

    public static bool IsAllowed(string? uri, bool webClient) => TryParse(uri, out var parsed) && IsAllowed(parsed, webClient);

    public static bool IsAllowed(Uri uri, bool webClient)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!TryParse(uri.OriginalString, out var parsed))
        {
            return false;
        }

        return parsed.Scheme == Uri.UriSchemeHttps || (!webClient && IsLoopback(parsed));
    }

    public static bool IsLoopback(Uri uri) =>
        uri is not null && uri.Scheme == Uri.UriSchemeHttp && IsLoopbackHost(uri.Host);

    /// <summary>Whether <paramref name="host"/> (as <see cref="Uri.Host"/> writes it, brackets kept for IPv6) is one of the three loopback hosts.</summary>
    public static bool IsLoopbackHost(string host) => LoopbackHosts.Contains(host, StringComparer.Ordinal);

    /// <summary>Whether <paramref name="requested"/> matches one of <paramref name="registered"/> under the rule.</summary>
    public static bool Matches(string requested, IReadOnlyList<string> registered)
    {
        ArgumentNullException.ThrowIfNull(registered);

        if (!TryParse(requested, out var asked))
        {
            return false;
        }

        foreach (var candidate in registered)
        {
            if (!TryParse(candidate, out var known))
            {
                continue;
            }

            if (known.Scheme == Uri.UriSchemeHttps && string.Equals(candidate, requested, StringComparison.Ordinal))
            {
                return true;
            }

            if (IsLoopback(known) && IsLoopback(asked)
                && string.Equals(known.Scheme, asked.Scheme, StringComparison.Ordinal)
                && string.Equals(known.Host, asked.Host, StringComparison.Ordinal)
                && string.Equals(Rest(candidate), Rest(requested), StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The authority as typed: the text between "://" and the first '/' or '?'.</summary>
    private static string Authority(string uri)
    {
        var rest = uri[(uri.IndexOf("://", StringComparison.Ordinal) + 3)..];
        var end = rest.IndexOfAny(['/', '?']);
        return end < 0 ? rest : rest[..end];
    }

    /// <summary>The path and query as typed (everything after the authority).</summary>
    private static string Rest(string uri)
    {
        var start = uri.IndexOf("://", StringComparison.Ordinal) + 3;
        return uri[(start + Authority(uri).Length)..];
    }

    /// <summary>A "." or ".." path segment, also written as %2e in either case.</summary>
    private static bool HasDotSegment(string pathAndQuery)
    {
        var query = pathAndQuery.IndexOf('?', StringComparison.Ordinal);
        var path = query < 0 ? pathAndQuery : pathAndQuery[..query];
        return path.Split('/').Any(segment =>
            segment.Replace("%2e", ".", StringComparison.OrdinalIgnoreCase) is "." or "..");
    }
}
