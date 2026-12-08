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

        IReadOnlyList<string>? narrowedTo = null;
        if (request.IsRefreshTokenGrantType() && request.Scope is { Length: > 0 } scope)
        {
            var wanted = scope.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var held = (principal.GetClaim(AgentClaims.Scope) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (wanted.Except(held, StringComparer.Ordinal).Any())
            {
                return Refuse(Errors.InvalidScope, "A refresh can only narrow the grant's scope.");
            }

            narrowedTo = wanted;
        }

        return new AgentSignInResult(principal, grantId, request.IsAuthorizationCodeGrantType(), narrowedTo);
    }

    public static IResult InvalidGrant(string description) => Refuse(Errors.InvalidGrant, description);

    private static IResult Refuse(string error, string description) => Results.Forbid(
        new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
            [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
        }),
        [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
}
