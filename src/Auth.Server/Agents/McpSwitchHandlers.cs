using Auth.Server.Login;
using Microsoft.AspNetCore;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → How the switch is built. OpenIddict claims its endpoint paths when the builder runs, before the manifest is read; while the
/// feature is off these handlers skip the request, and the rest of the pipeline gives the answer of an unmapped path.
/// </summary>
public sealed class McpAuthorizationSwitch(McpFeature feature) : IOpenIddictServerHandler<OpenIddictServerEvents.ExtractAuthorizationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ExtractAuthorizationRequestContext>()
            .UseSingletonHandler<McpAuthorizationSwitch>()
            .SetOrder(OpenIddictServerAspNetCoreHandlers.ExtractGetOrPostRequest<OpenIddictServerEvents.ExtractAuthorizationRequestContext>.Descriptor.Order - 1_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.ExtractAuthorizationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!feature.Enabled)
        {
            context.SkipRequest();
        }

        return ValueTask.CompletedTask;
    }
}

public sealed class McpConfigurationSwitch(McpFeature feature) : IOpenIddictServerHandler<OpenIddictServerEvents.ExtractConfigurationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ExtractConfigurationRequestContext>()
            .UseSingletonHandler<McpConfigurationSwitch>()
            .SetOrder(OpenIddictServerAspNetCoreHandlers.ExtractGetRequest<OpenIddictServerEvents.ExtractConfigurationRequestContext>.Descriptor.Order - 1_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.ExtractConfigurationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!feature.Enabled)
        {
            context.SkipRequest();
        }

        return ValueTask.CompletedTask;
    }
}

/// <summary>The token path of spec 0023 only; ordered before JsonLoginRequestHandler, so UnhandledTokenRequestGuard never answers it.</summary>
public sealed class McpTokenSwitch(McpFeature feature) : IOpenIddictServerHandler<OpenIddictServerEvents.ExtractTokenRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ExtractTokenRequestContext>()
            .AddFilter<OpenIddictServerAspNetCoreHandlerFilters.RequireHttpRequest>()
            .UseSingletonHandler<McpTokenSwitch>()
            .SetOrder(JsonLoginRequestHandler.Descriptor.Order - 100)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.ExtractTokenRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var http = context.Transaction.GetHttpRequest()?.HttpContext;
        if (http is not null && McpPaths.IsToken(http.Request.Path) && !feature.Enabled)
        {
            context.SkipRequest();
        }

        return ValueTask.CompletedTask;
    }
}
