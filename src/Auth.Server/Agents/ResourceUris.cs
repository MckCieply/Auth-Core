namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Configuration: the rules of a configured resource, and the normalization of a requested one. Works on the text: System.Uri
/// would remove dot segments and decode escapes, which the spec forbids.
/// </summary>
public static class ResourceUris
{
    public static bool IsConfigurable(string? value, bool isDevelopment)
    {
        if (string.IsNullOrEmpty(value) || Normalize(value) is not { } normalized || normalized != value)
        {
            return false;   // not absolute, or not already in the normalized form (upper case, a default port, a root path)
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || value.EndsWith('/'))
        {
            return false;
        }

        if (uri.Scheme == Uri.UriSchemeHttps)
        {
            return true;
        }

        return isDevelopment && uri.Scheme == Uri.UriSchemeHttp && uri.Host is "localhost" or "127.0.0.1";
    }

    /// <summary>
    /// The requested value with its scheme and host lowercased, a default port removed and a path of exactly "/" removed; nothing else.
    /// <see langword="null"/> for a value that is not an absolute http(s) URI or that has a query, a fragment or user info.
    /// </summary>
    public static string? Normalize(string? requested)
    {
        if (string.IsNullOrEmpty(requested) || requested.Length > 2000 || requested.Any(c => c <= ' ' || c > '~'))
        {
            return null;
        }

        var schemeEnd = requested.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd <= 0)
        {
            return null;
        }

        var scheme = requested[..schemeEnd].ToLowerInvariant();
        if (scheme is not ("http" or "https"))
        {
            return null;
        }

        var rest = requested[(schemeEnd + 3)..];
        if (rest.Contains('?', StringComparison.Ordinal) || rest.Contains('#', StringComparison.Ordinal))
        {
            return null;
        }

        var slash = rest.IndexOf('/', StringComparison.Ordinal);
        var authority = slash < 0 ? rest : rest[..slash];
        var path = slash < 0 ? "" : rest[slash..];
        if (authority.Length == 0 || authority.Contains('@', StringComparison.Ordinal))
        {
            return null;
        }

        if (authority.EndsWith(':'))
        {
            return null;   // an empty port: "https://host:/mcp" is not the normal form (no port, or a non-default one)
        }

        authority = authority.ToLowerInvariant();
        var defaultPort = scheme == "https" ? ":443" : ":80";
        if (authority.EndsWith(defaultPort, StringComparison.Ordinal) && !authority.EndsWith("]" + defaultPort[1..], StringComparison.Ordinal))
        {
            authority = authority[..^defaultPort.Length];
        }

        if (path == "/")
        {
            path = "";
        }

        var normalized = scheme + "://" + authority + path;
        return Uri.TryCreate(normalized, UriKind.Absolute, out _) ? normalized : null;
    }

    /// <summary>The configured resource the requested value names after normalization, compared character for character; or null.</summary>
    public static string? Match(string? requested, IReadOnlyList<string> configured)
    {
        ArgumentNullException.ThrowIfNull(configured);

        return Normalize(requested) is { } normalized
            ? configured.FirstOrDefault(c => string.Equals(c, normalized, StringComparison.Ordinal))
            : null;
    }
}
