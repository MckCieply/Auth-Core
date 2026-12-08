using Auth.Server.Network;
using Microsoft.AspNetCore;
using OpenIddict.Server;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → How errors reach the consent URL: before OpenIddict reads the client, checks the sizes and resolves a metadata-document
/// client, so the client exists when OpenIddict looks it up. Also refuses a blocked client or host.
/// </summary>
public sealed class AgentClientResolver(ClientMetadataResolver resolver, AgentClientStore store)
    : IOpenIddictServerHandler<OpenIddictServerEvents.ValidateAuthorizationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ValidateAuthorizationRequestContext>()
            .UseScopedHandler<AgentClientResolver>()
            .SetOrder(Math.Min(
                OpenIddictServerHandlers.Authentication.ValidateClientIdParameter.Descriptor.Order,
                OpenIddictServerHandlers.Authentication.ValidateAuthentication.Descriptor.Order) - 1_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(OpenIddictServerEvents.ValidateAuthorizationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var http = context.Transaction.GetHttpRequest()!.HttpContext;
        var query = http.Request.Query;
        if (http.Request.QueryString.Value?.Length > AuthorizeParameters.MaxQueryBytes
            || query["client_id"].Count > 1
            || query["client_id"].ToString().Length > AuthorizeParameters.MaxClientId
            || query["state"].ToString().Length > AuthorizeParameters.MaxState
            || query["scope"].ToString().Length > AuthorizeParameters.MaxScope
            || query["redirect_uri"].ToString().Length > RedirectUriRule.MaxLength)
        {
            context.Reject(AgentErrors.InvalidRequest, "The request is too large.");
            return;
        }

        var clientId = query["client_id"].ToString();
        if (clientId.Length == 0)
        {
            return;   // OpenIddict's own check answers a missing client_id
        }

        if (ClientMetadataUrl.IsMetadataUrl(clientId)
            && await resolver.ResolveAsync(clientId, ClientAddress.PartitionOf(http), http.RequestAborted) is { } error)
        {
            context.Reject(error, "The client cannot be used.");
            return;
        }

        if (await store.FindByClientIdAsync(clientId, http.RequestAborted) is { } client
            && (client.BlockedAt is not null || await store.AnyHostBlockedAsync(BlockableHosts(client.ClientId), http.RequestAborted)))
        {
            context.Reject(AgentErrors.InvalidClient, "The client cannot be used.");
        }
    }

    /// <summary>The metadata URL's host; redirect hosts are checked by <see cref="AgentRedirectUriValidator"/>, which reads them.</summary>
    private static IEnumerable<string> BlockableHosts(string clientId) =>
        ClientMetadataUrl.IsMetadataUrl(clientId) ? [clientId] : [];
}
