using System.Collections.Immutable;
using Auth.Server.Tenancy;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Server metadata: the document of the three metadata paths, written from <c>Auth:Tokens:Issuer</c> only. Runs after OpenIddict's
/// own handlers of the event (after <c>AttachAdditionalMetadata</c>, the last of them in 7.7.1) and replaces what they attached;
/// <see cref="McpMetadataTrimmer"/> then removes every other field.
/// </summary>
public sealed class McpMetadataWriter(McpFeature feature, ManifestHolder holder)
    : IOpenIddictServerHandler<OpenIddictServerEvents.HandleConfigurationRequestContext>
{
    public static readonly IReadOnlyList<string> Fields =
    [
        "issuer", "authorization_endpoint", "token_endpoint", "registration_endpoint", "jwks_uri", "response_types_supported",
        "response_modes_supported", "grant_types_supported", "code_challenge_methods_supported", "token_endpoint_auth_methods_supported",
        "scopes_supported", "client_id_metadata_document_supported", "authorization_response_iss_parameter_supported",
    ];

    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.HandleConfigurationRequestContext>()
            .UseSingletonHandler<McpMetadataWriter>()
            // A lower order runs first. AttachIssuer has int.MaxValue - 100_000 and every other Attach* handler a higher order, up to
            // AttachAdditionalMetadata; running after that one means no OpenIddict handler writes the context after this writer.
            .SetOrder(OpenIddictServerHandlers.Discovery.AttachAdditionalMetadata.Descriptor.Order + 1_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.HandleConfigurationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // The issuer exactly as OpenIddict has it (SetIssuer with the configured Uri), so the document's issuer equals the tokens' iss
        // (RFC 8414 section 3.3); the addresses are built from it without a doubled slash.
        context.Issuer = new Uri(feature.Issuer, UriKind.Absolute);
        var issuer = context.Issuer.AbsoluteUri.TrimEnd('/');
        context.AuthorizationEndpoint = new Uri(issuer + "/oauth/authorize", UriKind.Absolute);
        context.TokenEndpoint = new Uri(issuer + "/oauth/token", UriKind.Absolute);
        context.JsonWebKeySetEndpoint = new Uri(issuer + "/.well-known/jwks.json", UriKind.Absolute);
        context.DeviceAuthorizationEndpoint = null;
        context.EndSessionEndpoint = null;
        context.IntrospectionEndpoint = null;
        context.PushedAuthorizationEndpoint = null;
        context.RevocationEndpoint = null;
        context.UserInfoEndpoint = null;

        Replace(context.ResponseTypes, OpenIddictConstants.ResponseTypes.Code);
        Replace(context.ResponseModes, OpenIddictConstants.ResponseModes.Query);
        Replace(context.GrantTypes, OpenIddictConstants.GrantTypes.AuthorizationCode, OpenIddictConstants.GrantTypes.RefreshToken);
        Replace(context.CodeChallengeMethods, OpenIddictConstants.CodeChallengeMethods.Sha256);
        Replace(context.TokenEndpointAuthenticationMethods, OpenIddictConstants.ClientAuthenticationMethods.None);
        context.Scopes.Clear();
        context.Claims.Clear();
        context.IdTokenSigningAlgorithms.Clear();
        context.SubjectTypes.Clear();
        context.PromptValues.Clear();

        context.Metadata.Clear();
        if (feature.Option.DynamicRegistration)
        {
            context.Metadata["registration_endpoint"] = issuer + "/oauth/register";
        }

        // The JSON array of scopes is written here, not through context.Scopes, whose set does not keep the catalog order.
        context.Metadata["scopes_supported"] = new OpenIddictParameter(
            ImmutableArray.CreateRange<string?>([.. AgentScopes.ProductPermissions(holder.Current), AgentScopes.OfflineAccess]));
        context.Metadata["client_id_metadata_document_supported"] = feature.Option.SelfRegistration;
        context.Metadata["authorization_response_iss_parameter_supported"] = true;
        return ValueTask.CompletedTask;
    }

    private static void Replace(HashSet<string> set, params string[] values)
    {
        set.Clear();
        foreach (var value in values)
        {
            set.Add(value);
        }
    }
}

/// <summary>
/// Spec 0023 → Server metadata, last rule: "it removes every other field". Runs just before OpenIddict writes the JSON, and puts the fields in
/// <see cref="McpMetadataWriter.Fields"/> order, so the document is the pinned one whatever OpenIddict attached.
/// </summary>
public sealed class McpMetadataTrimmer : IOpenIddictServerHandler<OpenIddictServerEvents.ApplyConfigurationResponseContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ApplyConfigurationResponseContext>()
            .UseSingletonHandler<McpMetadataTrimmer>()
            .SetOrder(OpenIddictServerAspNetCoreHandlers.ProcessJsonResponse<OpenIddictServerEvents.ApplyConfigurationResponseContext>.Descriptor.Order - 1_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.ApplyConfigurationResponseContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Response.Error is not null)
        {
            return ValueTask.CompletedTask;
        }

        // A new response, not Remove then Set on the old one: OpenIddictMessage keeps a Dictionary, whose freed slots are reused last
        // freed first, so removing and adding back reverses the order (checked on 7.7.1). A fresh dictionary enumerates in insertion order.
        // LoginResponseShaper assigns a new OpenIddictResponse the same way.
        var shaped = new OpenIddictResponse();
        foreach (var field in McpMetadataWriter.Fields)
        {
            if (context.Response.GetParameter(field) is { } value)
            {
                shaped.SetParameter(field, value);
            }
        }

        context.Response = shaped;
        return ValueTask.CompletedTask;
    }
}
