using Auth.Server.Sessions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Token endpoint, "Where it runs". OpenIddict has validated the code (PKCE, redirect URI, presenter, single use) or the
/// refresh token before this runs. This endpoint checks what OpenIddict does not know (grant_id, resource, scope) and hands the rest to
/// AgentSignInResult, which checks the grant under its locks.
/// </summary>
public static class AgentTokenEndpoint
{
    public static async Task<IResult> HandleAsync(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);

        var request = http.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("The token request is missing.");
        var result = await http.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        if (result.Principal is not { } principal
            || !Guid.TryParse(principal.GetClaim(AgentClaims.GrantId), out var grantId))
        {
            return InvalidGrant("The token does not belong to an agent's grant.");
        }

        if (!principal.GetPresenters().Contains(request.ClientId ?? "", StringComparer.Ordinal))
        {
            return InvalidGrant("The token was issued to another client.");
        }

        var granted = principal.GetResources().SingleOrDefault();
        if ((string?)request.GetParameter("resource") is { Length: > 0 } asked
            && !string.Equals(ResourceUris.Normalize(asked), ResourceUris.Normalize(granted), StringComparison.Ordinal))
        {
            return InvalidGrant("The resource is not the grant's.");
        }

        // A refresh with a scope narrows the TOKEN, never the grant (RFC 6749 section 6): the subset check against the grant's consented
        // permissions runs in AgentSignInResult, under the grant's lock. offline_access and the OpenID Connect names were dropped from
        // the scope when the form was read (OAuthFormRequestHandler), so a scope that was only those arrives here as absent.
        string[]? narrowedTo = null;
        if (request.IsRefreshTokenGrantType() && request.Scope is { Length: > 0 } scope)
        {
            narrowedTo = scope.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (narrowedTo.Length == 0)
            {
                // A scope of spaces only names no permission; it would narrow the grant to nothing, which no refresh may do.
                return Refuse(Errors.InvalidScope, "The scope names no permission.");
            }
        }

        return new AgentSignInResult(principal, grantId, request.IsAuthorizationCodeGrantType(), narrowedTo);
    }

    public static IResult InvalidGrant(string description) => Refuse(Errors.InvalidGrant, description);

    public static IResult Refuse(string error, string description) => Results.Forbid(
        new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
            [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
        }),
        [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
}
