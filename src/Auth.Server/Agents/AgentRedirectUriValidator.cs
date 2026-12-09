using Microsoft.AspNetCore;
using OpenIddict.Abstractions;
using OpenIddict.Server;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Matching a redirect URI: replaces OpenIddict's ValidateClientRedirectUri at its order. An agent's client is matched by
/// <see cref="RedirectUriRule.Matches"/> (loopback port ignored) and its hosts against the blocks; any other application keeps OpenIddict's
/// exact check. redirect_uri is required here even with one registered URI.
/// </summary>
public sealed class AgentRedirectUriValidator(IOpenIddictApplicationManager applications, AgentClientStore store)
    : IOpenIddictServerHandler<OpenIddictServerEvents.ValidateAuthorizationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ValidateAuthorizationRequestContext>()
            .AddFilter<OpenIddictServerHandlerFilters.RequireDegradedModeDisabled>()
            .UseScopedHandler<AgentRedirectUriValidator>()
            .SetOrder(OpenIddictServerHandlers.Authentication.ValidateClientRedirectUri.Descriptor.Order)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(OpenIddictServerEvents.ValidateAuthorizationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var cancellation = context.CancellationToken;
        if (string.IsNullOrEmpty(context.RedirectUri))
        {
            context.Reject(AgentErrors.InvalidRequest, "The redirect_uri parameter is required.");
            return;
        }

        var application = await applications.FindByClientIdAsync(context.ClientId!, cancellation);
        if (application is null)
        {
            context.Reject(AgentErrors.InvalidClient, "The client is unknown.");
            return;
        }

        if (await store.FindByClientIdAsync(context.ClientId!, cancellation) is null)
        {
            if (!await applications.ValidateRedirectUriAsync(application, context.RedirectUri, cancellation))
            {
                context.Reject(AgentErrors.InvalidRequest, "The redirect_uri is not valid for this client.");
            }

            return;
        }

        // Review 1, P1-1: a requested value that fails the structural checks is refused before any comparison.
        if (!RedirectUriRule.TryParse(context.RedirectUri, out _))
        {
            context.Reject(AgentErrors.InvalidRedirectUri, "The redirect_uri is not valid.");
            return;
        }

        var registered = await applications.GetRedirectUrisAsync(application, cancellation);
        if (!RedirectUriRule.Matches(context.RedirectUri, registered)
            || await store.AnyHostBlockedAsync([context.RedirectUri], cancellation))
        {
            context.Reject(AgentErrors.InvalidRedirectUri, "The redirect_uri is not registered for this client.");
        }
    }
}
