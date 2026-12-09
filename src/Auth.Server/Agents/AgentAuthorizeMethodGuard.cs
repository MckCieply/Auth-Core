using Microsoft.AspNetCore;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Authorization endpoint: <c>GET /auth/oauth/authorize</c> only. OpenIddict also reads a form POST; this handler refuses every
/// other method before OpenIddict reads the body of a POST (so no body is read), and every later check reads the query, the one source OpenIddict reads for a GET (review 1, P2-2).
/// </summary>
public sealed class AgentAuthorizeMethodGuard : IOpenIddictServerHandler<OpenIddictServerEvents.ExtractAuthorizationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ExtractAuthorizationRequestContext>()
            .AddFilter<OpenIddictServerAspNetCoreHandlerFilters.RequireHttpRequest>()
            .UseSingletonHandler<AgentAuthorizeMethodGuard>()
            .SetOrder(OpenIddictServerAspNetCoreHandlers.ExtractGetOrPostRequest<OpenIddictServerEvents.ExtractAuthorizationRequestContext>.Descriptor.Order - 500)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.ExtractAuthorizationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!HttpMethods.IsGet(context.Transaction.GetHttpRequest()!.Method))
        {
            context.Reject(AgentErrors.InvalidRequest, "The authorization endpoint accepts GET only.");
        }

        return ValueTask.CompletedTask;
    }
}
