using Microsoft.AspNetCore;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Auth.Server.Agents;

/// <summary>
/// RFC 6749 sections 5.2 and 6: a refresh whose scope exceeds what was granted is <c>invalid_scope</c>. OpenIddict answers
/// <c>invalid_grant</c> (ID2052) in ValidateGrantedScopes; for an agent's refresh token (a principal with a grant_id, on
/// /auth/oauth/token only) this runs just before it and refuses with the RFC's code. A person's refresh keeps OpenIddict's own answer.
/// </summary>
public sealed class AgentRefreshScopeCheck : IOpenIddictServerHandler<OpenIddictServerEvents.ValidateTokenRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ValidateTokenRequestContext>()
            .AddFilter<OpenIddictServerAspNetCoreHandlerFilters.RequireHttpRequest>()
            .UseSingletonHandler<AgentRefreshScopeCheck>()
            .SetOrder(OpenIddictServerHandlers.Exchange.ValidateGrantedScopes.Descriptor.Order - 1)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.ValidateTokenRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Request.IsRefreshTokenGrantType()
            && McpPaths.IsToken(context.Transaction.GetHttpRequest()!.Path)
            && context.RefreshTokenPrincipal?.GetClaim(AgentClaims.GrantId) is { Length: > 0 }
            && !context.Request.GetScopes().ToHashSet(StringComparer.Ordinal).IsSubsetOf(context.RefreshTokenPrincipal.GetScopes()))
        {
            context.Reject(Errors.InvalidScope, "The scope exceeds what the grant was given.");
        }

        return ValueTask.CompletedTask;
    }
}
