using System.Security.Claims;
using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.Server.Tenancy;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Auth.Server.Agents;

public sealed record AgentPrincipalValues(
    Guid UserId, Guid CompanyId, CompanyKind Kind, IReadOnlyList<string> Permissions, string ClientId, Guid GrantId, string Resource,
    string AuthorizationId, IReadOnlyList<string>? GrantedScopes = null);

/// <summary>
/// Spec 0023 → The agent principal: the only builder of the principal of an agent's code and tokens. It never starts from a person's
/// principal, so it carries no session_* claim; it has the client as presenter and the grant's resource as its only resource, and it carries
/// the grant's authorization, so OpenIddict makes no ad-hoc one.
/// </summary>
public static class AgentPrincipal
{
    public static ClaimsPrincipal Create(AgentPrincipalValues values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var identity = new ClaimsIdentity(TokenValidationParameters.DefaultAuthenticationType, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, values.UserId.ToString())
            .SetClaim(TenantClaims.OrgId, values.CompanyId.ToString())
            .SetClaim(TenantClaims.OrgKind, SpaceKinds.NameOf(values.Kind))
            .SetClaim(AgentClaims.ClientId, values.ClientId)
            .SetClaim(AgentClaims.GrantId, values.GrantId.ToString())
            .SetClaim(AgentClaims.Scope, string.Join(' ', values.Permissions));
        identity.AddClaim(new Claim(TenantClaims.Roles, "[]", JsonClaimValueTypes.JsonArray));
        identity.AddClaim(new Claim(TenantClaims.Permissions, JsonSerializer.Serialize(values.Permissions), JsonClaimValueTypes.JsonArray));

        var principal = new ClaimsPrincipal(identity);
        principal.SetPresenters(values.ClientId)
            .SetResources(values.Resource)
            .SetAudiences(values.Resource)
            .SetAuthorizationId(values.AuthorizationId)
            .SetScopes(values.GrantedScopes ?? values.Permissions)
            .SetDestinations(_ => [Destinations.AccessToken]);
        return principal;
    }
}
