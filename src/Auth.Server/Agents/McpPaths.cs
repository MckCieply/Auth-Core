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

    public static bool IsMetadata(PathString path) =>
        Metadata.Any(m => path.Equals(m, StringComparison.OrdinalIgnoreCase));

    public static bool IsToken(PathString path) => path.Equals(Token, StringComparison.OrdinalIgnoreCase);

    /// <summary>The five paths that answer CORS (spec 0023 → CORS on the public OAuth endpoints).</summary>
    public static bool IsCors(PathString path) =>
        IsMetadata(path) || IsToken(path) || path.Equals(Register, StringComparison.OrdinalIgnoreCase);
}
