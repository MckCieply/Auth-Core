using Microsoft.AspNetCore;
using Auth.Server.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Token endpoint: the answer's scope member names the permissions of the token just issued, from the issued principal's scope
/// claim. OpenIddict writes scope from principal scopes; an agent principal's scopes are exactly its permissions (AgentPrincipal,
/// AgentNoIdentityTokenHandler), and this handler states the answer's scope from the scope claim itself, after OpenIddict's own sign-in
/// parameters, on /auth/oauth/token only. A refresh narrowed by scope reports the narrowed set.
/// </summary>
public sealed class AgentTokenScopeHandler : IOpenIddictServerHandler<OpenIddictServerEvents.ProcessSignInContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ProcessSignInContext>()
            .AddFilter<OpenIddictServerAspNetCoreHandlerFilters.RequireHttpRequest>()
            .UseSingletonHandler<AgentTokenScopeHandler>()
            .SetOrder(OpenIddictServerHandlers.AttachSignInParameters.Descriptor.Order + 1_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.ProcessSignInContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.EndpointType is OpenIddictServerEndpointType.Token
            && McpPaths.IsToken(context.Transaction.GetHttpRequest()!.Path)
            && context.Principal?.GetClaim(AgentClaims.GrantId) is { Length: > 0 })
        {
            context.Response.Scope = context.Principal.GetClaim(AgentClaims.Scope) ?? string.Empty;
            // The same constant the access token's own lifetime is set from (TokenOptions.AccessTokenLifetime, OpenIddictSetup), so the
            // answer's expires_in and the JWT's exp - iat cannot drift apart; a test compares the two.
            context.Response.ExpiresIn = (long)TokenOptions.AccessTokenLifetime.TotalSeconds;
        }

        return ValueTask.CompletedTask;
    }
}
