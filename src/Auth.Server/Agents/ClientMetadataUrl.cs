namespace Auth.Server.Agents;

/// <summary>Spec 0023 → Client ID Metadata Documents, the URL rules (Decision 28: port 443 and no query).</summary>
public static class ClientMetadataUrl
{
    public const int MaxLength = 512;
    private const string Scheme = "https://";

    public static bool IsMetadataUrl(string clientId) => clientId.StartsWith(Scheme, StringComparison.Ordinal);

    public static bool IsValid(string url)
    {
        ArgumentNullException.ThrowIfNull(url);

        // Printable ASCII only: no space, no control character, no host or path that a browser would show differently.
        if (url.Length > MaxLength || !IsMetadataUrl(url) || url.Any(c => c is < '!' or > '~')
            || url.Contains('?', StringComparison.Ordinal) || url.Contains('#', StringComparison.Ordinal)
            || url.Contains('\\', StringComparison.Ordinal))
        {
            return false;
        }

        var pathStart = url.IndexOf('/', Scheme.Length);
        if (pathStart < 0 || url.Length - pathStart == 1)
        {
            return false;   // an empty path, or the path "/"
        }

        var authority = url[Scheme.Length..pathStart];
        if (authority.Contains('@', StringComparison.Ordinal) || !Uri.TryCreate(url, UriKind.Absolute, out var parsed)
            || parsed.HostNameType != UriHostNameType.Dns || parsed.Host.EndsWith('.') || parsed.Port != 443)
        {
            return false;
        }

        // The raw segments, so neither "." nor ".." nor their percent-encoded forms pass. Uri has already removed raw dot segments from
        // parsed.AbsolutePath, which is why the text itself is read.
        return url[(pathStart + 1)..].Split('/').All(segment => Uri.UnescapeDataString(segment) is not ("." or ".."));
    }
}
