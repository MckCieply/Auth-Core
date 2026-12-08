using Microsoft.AspNetCore;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Auth.Server.Agents;

/// <summary>Spec 0023 → Operator commands: a blocked client gets invalid_client at the token endpoint, on /auth/oauth/token only.</summary>
public sealed class AgentTokenClientCheck(AgentClientStore store) : IOpenIddictServerHandler<OpenIddictServerEvents.ValidateTokenRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ValidateTokenRequestContext>()
            .AddFilter<OpenIddictServerAspNetCoreHandlerFilters.RequireHttpRequest>()
            .UseScopedHandler<AgentTokenClientCheck>()
            .SetOrder(OpenIddictServerHandlers.Exchange.ValidateClientIdParameter.Descriptor.Order + 1)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(OpenIddictServerEvents.ValidateTokenRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var http = context.Transaction.GetHttpRequest()!.HttpContext;
        if (!McpPaths.IsToken(http.Request.Path) || context.ClientId is not { Length: > 0 } clientId)
        {
            return;
        }

        if (await store.IsBlockedAsync(clientId, http.RequestAborted))
        {
            context.Reject(Errors.InvalidClient, "The client cannot be used.");
        }
    }
}
