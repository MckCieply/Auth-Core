using Auth.Server.Account;
using Auth.Server.Api;
using Auth.Server.Login;
using Auth.Server.Providers;
using Auth.Server.Sessions;
using Auth.Server.Signup;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Http;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;

namespace Auth.Server.Tokens;

/// <summary>
/// Adds <c>docs_url</c> to the error answers OpenIddict writes on our nine token paths (spec 0022, B1). It runs after
/// <see cref="LoginResponseShaper"/> and before OpenIddict serializes the response. Another token endpoint (a future OAuth token endpoint)
/// keeps OpenIddict's answer; a code outside the catalog gets no field. The refresh and switch answers that
/// <c>SessionResponseHandler</c> writes itself get the field there, since this handler does not run for them.
/// </summary>
public sealed class DocsUrlResponseHandler : IOpenIddictServerHandler<OpenIddictServerEvents.ApplyTokenResponseContext>
{
    public const string Parameter = "docs_url";

    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ApplyTokenResponseContext>()
            .AddFilter<OpenIddictServerAspNetCoreHandlerFilters.RequireHttpRequest>()
            .UseSingletonHandler<DocsUrlResponseHandler>()
            .SetOrder(LoginResponseShaper.Descriptor.Order + 100)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    internal static bool IsDocumentedTokenPath(PathString path) =>
        JsonLoginRequestHandler.IsLoginPath(path) || RefreshRequestHandler.IsRefreshPath(path) || SessionPaths.IsSwitchPath(path)
        || SignupCompleteRequestHandler.IsCompletePath(path) || ProviderRequestHandler.IsProviderTokenPath(path)
        || SettingsRequestHandler.IsSettingsTokenPath(path);

    public ValueTask HandleAsync(OpenIddictServerEvents.ApplyTokenResponseContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var path = context.Transaction.GetHttpRequest()?.Path ?? default;
        if (IsDocumentedTokenPath(path) && ErrorCatalog.TryGetDocsUrl(context.Response.Error, out var url))
        {
            context.Response[Parameter] = url;
        }

        return ValueTask.CompletedTask;
    }
}
