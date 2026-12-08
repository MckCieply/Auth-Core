using Auth.Server.Network;
using Auth.Infrastructure.Persistence;
using Microsoft.AspNetCore;
using OpenIddict.Abstractions;
using OpenIddict.Server;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → How errors reach the consent URL: before OpenIddict reads the client, checks the sizes and resolves a metadata-document
/// client, so the client exists when OpenIddict looks it up. Also refuses a blocked client or host.
/// </summary>
public sealed class AgentClientResolver(ClientMetadataResolver resolver, AgentClientStore store, IOpenIddictApplicationManager applications)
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

        if (AuthorizeParameters.Names.Any(n => query[n].ToString().Any(char.IsControl)))
        {
            // NUL cannot be stored (jsonb, text) and no control character belongs in an OAuth parameter here.
            context.Reject(AgentErrors.InvalidRequest, "A parameter holds a control character.");
            return;
        }

        var clientId = query["client_id"].ToString();
        if (clientId.Length == 0)
        {
            return;   // OpenIddict's own check answers a missing client_id
        }

        // An operator's block stops the request before any fetch: a blocked metadata client is not fetched again.
        var isDocument = ClientMetadataUrl.IsMetadataUrl(clientId);
        if (await store.FindByClientIdAsync(clientId, http.RequestAborted) is { } known && await IsBlockedAsync(known, http.RequestAborted))
        {
            context.Reject(AgentErrors.InvalidClient, "The client cannot be used.");
            return;
        }

        if (isDocument
            && await resolver.ResolveAsync(clientId, ClientAddress.PartitionOf(http), http.RequestAborted) is { } error)
        {
            context.Reject(error, "The client cannot be used.");
            return;
        }

        var application = await applications.FindByClientIdAsync(clientId, http.RequestAborted);
        var client = await store.FindByClientIdAsync(clientId, http.RequestAborted);
        if (application is null || (client is not null && await IsBlockedAsync(client, http.RequestAborted)))
        {
            // Unknown (never registered, or pruned) and blocked clients are the same answer: the page asks the person to restart the agent.
            context.Reject(AgentErrors.InvalidClient, "The client cannot be used.");
        }
    }

    /// <summary>
    /// Blocked by the operator, or by a host block that covers the metadata URL, the client_uri or any registered redirect URI of the client
    /// (spec 0023, Operator commands), not only the redirect URI of this request.
    /// </summary>
    private async Task<bool> IsBlockedAsync(AgentClient client, CancellationToken cancellationToken)
    {
        if (client.BlockedAt is not null)
        {
            return true;
        }

        var uris = new List<string>();
        if (ClientMetadataUrl.IsMetadataUrl(client.ClientId))
        {
            uris.Add(client.ClientId);
        }

        if (client.ClientUri is not null)
        {
            uris.Add(client.ClientUri);
        }

        if (await applications.FindByClientIdAsync(client.ClientId, cancellationToken) is { } application)
        {
            uris.AddRange(await applications.GetRedirectUrisAsync(application, cancellationToken));
        }

        return await store.AnyHostBlockedAsync(uris, cancellationToken);
    }
}
