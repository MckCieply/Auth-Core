using Microsoft.AspNetCore.Http;

namespace Auth.Server.Agents;

/// <summary>Spec 0023: every path the feature adds.</summary>
public static class McpPaths
{
    public const string OAuthPrefix = "/auth/oauth";
    public const string Authorize = "/auth/oauth/authorize";
    public const string Token = "/auth/oauth/token";
    public const string Register = "/auth/oauth/register";
    public const string Requests = "/auth/oauth/requests";
    public const string AccountAgents = "/auth/account/agents";
    public const string OrgAgents = "/auth/org/agents";
    public const string AuthorizationServerMetadata = "/.well-known/oauth-authorization-server/auth";
    public const string OpenIdAppendedMetadata = "/.well-known/openid-configuration/auth";
    public const string OpenIdMetadata = "/auth/.well-known/openid-configuration";

    public static IReadOnlyList<string> Metadata { get; } = [AuthorizationServerMetadata, OpenIdAppendedMetadata, OpenIdMetadata];

    /// <summary>
    /// The metadata paths, case-insensitive and with an optional trailing slash: OpenIddict matches its endpoint URIs that way, so a request
    /// it routes to the configuration endpoint must meet the same switch.
    /// </summary>
    public static bool IsMetadata(PathString path) => Metadata.Any(m => Is(path, m));

    /// <summary>The token path, case-insensitive and with an optional trailing slash, as OpenIddict matches a token endpoint.</summary>
    public static bool IsToken(PathString path) => Is(path, Token);

    /// <summary>The five paths that answer CORS (spec 0023 → CORS on the public OAuth endpoints); the routing matches the slash form too.</summary>
    public static bool IsCors(PathString path) => IsMetadata(path) || IsToken(path) || Is(path, Register);

    private static bool Is(PathString path, string exact) =>
        path.Equals(exact, StringComparison.OrdinalIgnoreCase) || path.Equals(exact + "/", StringComparison.OrdinalIgnoreCase);
}
