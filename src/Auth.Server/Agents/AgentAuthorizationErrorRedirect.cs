using Microsoft.AspNetCore;
using Microsoft.AspNetCore.WebUtilities;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → How errors reach the consent URL (Decision 7). Before every built-in handler of the authorization response: an error, with
/// no person's decision in the transaction, becomes <c>302 &lt;consent URL&gt;?error=&lt;code&gt;</c>, and the request ends here. So neither
/// OpenIddict's redirect to the client nor its error page runs. EnableErrorPassthrough is not used.
/// </summary>
public sealed class AgentAuthorizationErrorRedirect(McpFeature feature) : IOpenIddictServerHandler<OpenIddictServerEvents.ApplyAuthorizationResponseContext>
{
    public const string DecisionProperty = "auth:agent_decision";

    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ApplyAuthorizationResponseContext>()
            .AddFilter<OpenIddictServerAspNetCoreHandlerFilters.RequireHttpRequest>()
            .UseSingletonHandler<AgentAuthorizationErrorRedirect>()
            .SetOrder(int.MinValue + 1_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    /// <summary>Called by the endpoint just before it signs in or forbids after a person's decision: only then may OpenIddict redirect.</summary>
    public static void MarkDecision(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);

        var transaction = http.Features.Get<OpenIddictServerAspNetCoreFeature>()?.Transaction
            ?? throw new InvalidOperationException("The authorization request has no OpenIddict transaction.");
        transaction.Properties[DecisionProperty] = true;
    }

    public ValueTask HandleAsync(OpenIddictServerEvents.ApplyAuthorizationResponseContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (string.IsNullOrEmpty(context.Error) || context.Transaction.Properties.ContainsKey(DecisionProperty))
        {
            return ValueTask.CompletedTask;
        }

        var response = context.Transaction.GetHttpRequest()!.HttpContext.Response;
        response.StatusCode = StatusCodes.Status302Found;
        response.Headers.Location = QueryHelpers.AddQueryString(feature.ConsentUrl.AbsoluteUri, "error", context.Error);
        response.Headers.CacheControl = "no-store";
        response.Headers.Pragma = "no-cache";
        context.HandleRequest();
        return ValueTask.CompletedTask;
    }
}
