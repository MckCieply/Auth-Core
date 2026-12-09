using Auth.Server.Tenancy;
using Microsoft.AspNetCore;
using OpenIddict.Server;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Authorization endpoint, step 1, the checks this spec adds after OpenIddict's own: the 43-character challenge, resource,
/// scope, prompt, request, request_uri and duplicates. Each failure is a Reject, which the error redirect sends to the consent URL.
/// </summary>
public sealed class AgentAuthorizationRequestValidator(McpFeature feature, ManifestHolder manifest)
    : IOpenIddictServerHandler<OpenIddictServerEvents.ValidateAuthorizationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ValidateAuthorizationRequestContext>()
            .UseSingletonHandler<AgentAuthorizationRequestValidator>()
            .SetOrder(int.MaxValue - 100_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.ValidateAuthorizationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var query = context.Transaction.GetHttpRequest()!.Query;
        if (query["resource"].Count > 1)
        {
            // Spec: "resource: exactly one". A repeated resource is a target error, checked before the general duplicate rule.
            context.Reject(AgentErrors.InvalidTarget, "Exactly one resource is allowed.");
        }
        else if (AuthorizeParameters.HasDuplicate(query))
        {
            context.Reject(AgentErrors.InvalidRequest, "A parameter is given twice.");
        }
        else if (query.ContainsKey("request") || query.ContainsKey("request_uri"))
        {
            context.Reject(AgentErrors.InvalidRequest, "Request objects are not supported.");
        }
        else if (string.Equals(query["prompt"], "none", StringComparison.Ordinal))
        {
            context.Reject(AgentErrors.LoginRequired, "Every authorization asks the person.");
        }
        else if (query["code_challenge"].ToString().Length != AuthorizeParameters.ChallengeLength
                 || !query["code_challenge"].ToString().All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            context.Reject(AgentErrors.InvalidRequest, "The code_challenge must be 43 base64url characters.");
        }
        else if (ResourceUris.Match(query["resource"].ToString(), feature.Settings.Resources) is null)
        {
            context.Reject(AgentErrors.InvalidTarget, "The resource is not one this server issues tokens for.");
        }
        else if (AuthorizeParameters.RequestedPermissions(query["scope"], AgentScopes.ProductPermissions(manifest.Current)) is null)
        {
            context.Reject(AgentErrors.InvalidScope, "The scope names a permission agents cannot ask for.");
        }

        return ValueTask.CompletedTask;
    }
}
