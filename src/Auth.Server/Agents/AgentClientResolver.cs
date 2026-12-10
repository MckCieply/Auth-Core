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
public sealed class AgentClientResolver(ClientMetadataResolver resolver, AgentClientStore store, IOpenIddictApplicationManager applications, McpFeature feature)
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
        // The value includes the leading "?" and counts characters, so this refuses a query one longer than the spec's 8,192 bytes
        // (RFC 3986 does not count the "?"). Stricter, never looser; recorded as spec 0023 Amendment A3. Kestrel's request line refuses first.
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

        // An operator's block stops the request before any fetch: a blocked metadata client is not fetched again. The row and the
        // OpenIddict application are read once; only a metadata fetch (which writes both) makes a second read necessary.
        var isDocument = ClientMetadataUrl.IsMetadataUrl(clientId);
        var client = await store.FindByClientIdAsync(clientId, http.RequestAborted);
        object? application = null;
        var applicationRead = false;
        if (client is not null)
        {
            application = await applications.FindByClientIdAsync(clientId, http.RequestAborted);
            applicationRead = true;
            // With self_registration off only the clients the operator added exist (spec 0023, The switch): the rows stay, the clients do not work.
            if (AgentClientStore.IsSelfRegistered(client) && !feature.Option.SelfRegistration)
            {
                context.Reject(AgentErrors.InvalidClient, "The client cannot be used.");
                return;
            }

            if (await IsBlockedAsync(client, application, http.RequestAborted))
            {
                context.Reject(AgentErrors.InvalidClient, "The client cannot be used.");
                return;
            }
        }

        if (isDocument)
        {
            if (await resolver.ResolveAsync(clientId, AgentClientStore.PrefixOf(http), http.RequestAborted) is { } error)
            {
                context.Reject(error, "The client cannot be used.");
                return;
            }

            // The fetch writes or refreshes the row and the application: read them again.
            client = await store.FindByClientIdAsync(clientId, http.RequestAborted);
            applicationRead = false;
        }

        if (!applicationRead)
        {
            application = await applications.FindByClientIdAsync(clientId, http.RequestAborted);
        }

        if (application is null || (isDocument && client is not null && await IsBlockedAsync(client, application, http.RequestAborted)))
        {
            // Unknown (never registered, or pruned) and blocked clients are the same answer: the page asks the person to restart the agent.
            context.Reject(AgentErrors.InvalidClient, "The client cannot be used.");
        }
    }

    /// <summary>
    /// Blocked by the operator, or by a host block that covers the metadata URL, the client_uri or any registered redirect URI of the client
    /// (spec 0023, Operator commands), not only the redirect URI of this request.
    /// </summary>
    private async Task<bool> IsBlockedAsync(AgentClient client, object? application, CancellationToken cancellationToken)
    {
        if (client.BlockedAt is not null)
        {
            return true;
        }

        var redirects = application is not null
            ? await applications.GetRedirectUrisAsync(application, cancellationToken)
            : [];
        var uris = AgentClientStore.CoveredUris(client, redirects);

        return await store.AnyHostBlockedAsync(uris, cancellationToken);
    }
}
