using OpenIddict.Abstractions;
using OpenIddict.Server;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 line 102 and Decision 15: an agent never gets an ID token, and the openid it may send in its scope is neither granted nor
/// echoed. OpenIddict's own defaults give a principal without scopes the request's openid (AttachDefaultScopes), then issue an id_token
/// because the principal holds openid, and write openid into the access token's scope claim. This runs after those defaults and before the
/// token principals are prepared, for every principal that carries a grant_id: no identity token is generated or returned, and the scopes
/// the principal carries on to the code and the refresh token are only permissions, never openid, offline_access or another OpenID name.
/// </summary>
public sealed class AgentNoIdentityTokenHandler : IOpenIddictServerHandler<OpenIddictServerEvents.ProcessSignInContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ProcessSignInContext>()
            .UseSingletonHandler<AgentNoIdentityTokenHandler>()
            .SetOrder(OpenIddictServerHandlers.EvaluateGeneratedTokens.Descriptor.Order + 500)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.ProcessSignInContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Principal?.GetClaim(AgentClaims.GrantId) is not { Length: > 0 })
        {
            return ValueTask.CompletedTask;
        }

        context.GenerateIdentityToken = false;
        context.IncludeIdentityToken = false;
        context.Principal.SetScopes(context.Principal.GetScopes().Where(s => !AgentScopes.Dropped.Contains(s) && s != AgentScopes.OfflineAccess));
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// The principal carries the set the person approved (the authorization's scopes, not the grant's narrowed permissions) as its scopes, so OpenIddict lets a later refresh ask for any of it again (a token
/// narrowed once can be widened back to the grant). The access token itself holds only the permissions of the token just issued: its scope
/// claim is the principal's scope claim, which a refresh narrowed by scope and a demotion have already cut down. Runs after OpenIddict has
/// prepared the access token's own copy of the principal.
/// </summary>
public sealed class AgentAccessTokenScopeHandler : IOpenIddictServerHandler<OpenIddictServerEvents.ProcessSignInContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ProcessSignInContext>()
            .UseSingletonHandler<AgentAccessTokenScopeHandler>()
            .SetOrder(OpenIddictServerHandlers.PrepareAccessTokenPrincipal.Descriptor.Order + 500)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.ProcessSignInContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.AccessTokenPrincipal is { } access && access.GetClaim(AgentClaims.GrantId) is { Length: > 0 })
        {
            access.SetScopes((access.GetClaim(AgentClaims.Scope) ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }

        return ValueTask.CompletedTask;
    }
}
