using System.Security.Claims;
using OpenIddict.Abstractions;

namespace Auth.Server.Agents;

/// <summary>Spec 0023 → The agent access token: the claims an agent's principal adds to a person's.</summary>
public static class AgentClaims
{
    public const string GrantId = "grant_id";
    public const string ClientId = "client_id";
    public const string Scope = "scope";

    /// <summary>
    /// An agent's principal: it has a <c>grant_id</c>, or a presenter (a client). A person's principal has neither, because the person flows
    /// use anonymous clients. Never decided by the absence of the session claims.
    /// </summary>
    public static bool IsAgent(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return principal.HasClaim(c => c.Type == GrantId) || !principal.GetPresenters().IsDefaultOrEmpty;
    }

    /// <summary>A stored token of a client (an agent's): it has an application id. The person flows' tokens have none.</summary>
    public static async ValueTask<bool> IsAgentTokenAsync(IOpenIddictTokenManager tokens, object token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(token);

        return !string.IsNullOrEmpty(await tokens.GetApplicationIdAsync(token, cancellationToken));
    }
}
