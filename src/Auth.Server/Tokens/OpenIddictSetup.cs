using Auth.Infrastructure.Persistence;
using Auth.Server.Agents;
using Auth.Server.Account;
using Auth.Server.Keys;
using Auth.Server.Login;
using Auth.Server.Providers;
using Auth.Server.Sessions;
using Auth.Server.Signup;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using OpenIddict.Validation.AspNetCore;

namespace Auth.Server.Tokens;

public static class OpenIddictSetup
{
    /// <summary>
    /// Registers the OpenIddict server: RS256 JWT access tokens (unencrypted) and reference refresh tokens from the
    /// password and refresh-token flows, the token endpoint at <c>auth/login</c>, <c>auth/refresh</c>, <c>auth/switch</c> and <c>auth/signup/complete</c> in
    /// pass-through mode, and the JWKS endpoint at <c>auth/.well-known/jwks.json</c>.
    /// Signing and encryption credentials come from the mounted <paramref name="keys"/>, never from a generated certificate.
    /// </summary>
    /// <param name="isDevelopment">
    /// Outside Development the issuer and audience must be set explicitly in configuration: the class defaults are
    /// development identifiers and must never end up in a production token.
    /// </param>
    /// <exception cref="InvalidOperationException">
    /// <c>Auth:Tokens:Issuer</c> is not an absolute URI or <c>Auth:Tokens:Audience</c> is blank, or (outside
    /// Development) either key is missing from configuration.
    /// </exception>
    /// <param name="providers">The provider settings of spec 0011: OpenIddict's client registers the providers they configure.</param>
    public static IServiceCollection AddAuthOpenIddict(
        this IServiceCollection services, IConfiguration configuration, KeyMaterial keys, ProviderSettings providers, bool isDevelopment)
    {
        if (!isDevelopment)
        {
            foreach (var key in new[] { TokenOptions.IssuerKey, TokenOptions.AudienceKey })
            {
                if (string.IsNullOrWhiteSpace(configuration[key]))
                {
                    throw new InvalidOperationException($"Configuration value '{key}' must be set explicitly outside the Development environment.");
                }
            }
        }

        var section = configuration.GetSection(TokenOptions.SectionName);
        var tokens = section.Get<TokenOptions>() ?? new TokenOptions();

        if (!Uri.TryCreate(tokens.Issuer, UriKind.Absolute, out var issuer))
        {
            throw new InvalidOperationException($"Configuration value '{TokenOptions.IssuerKey}' must be an absolute URI.");
        }

        if (string.IsNullOrWhiteSpace(tokens.Audience))
        {
            throw new InvalidOperationException($"Configuration value '{TokenOptions.AudienceKey}' is missing or blank.");
        }

        services.Configure<TokenOptions>(section);

        services.AddOpenIddict()
            .AddCore(options => options.UseEntityFrameworkCore().UseDbContext<AuthDbContext>())
            .AddServer(options =>
            {
                options.SetIssuer(issuer)
                    .SetTokenEndpointUris(
                        McpPaths.Token.TrimStart('/'),
                        JsonLoginRequestHandler.LoginPath.TrimStart('/'),
                        RefreshRequestHandler.RefreshPath.TrimStart('/'),
                        SessionPaths.Switch.TrimStart('/'),
                        SignupCompleteEndpoint.Path.TrimStart('/'),
                        ProviderPaths.Exchange.TrimStart('/'),
                        ProviderPaths.Link.TrimStart('/'),
                        ProviderPaths.Finish.TrimStart('/'),
                        SettingsRequestHandler.UnlinkPath.TrimStart('/'),
                        SettingsRequestHandler.PasswordPath.TrimStart('/'))
                    .SetJsonWebKeySetEndpointUris("auth/.well-known/jwks.json")
                    // Spec 0023: the configuration endpoint serves the three metadata paths; McpMetadataWriter writes every address from the issuer, never from the request.
                    .SetConfigurationEndpointUris(McpPaths.Metadata.Select(p => p.TrimStart('/')).ToArray())
                    .SetAuthorizationEndpointUris(McpPaths.Authorize.TrimStart('/'));

                // Spec 0023: the authorization code flow, with S256 only. Resources and scopes are checked by Auth-Core, not by OpenIddict's stores (plan 0023, M3).
                options.AllowAuthorizationCodeFlow()
                    .RequireProofKeyForCodeExchange()
                    .DisableResourceValidation()
                    .IgnoreResourcePermissions()
                    .DisableScopeValidation()
                    .IgnoreScopePermissions();
                options.Configure(o => o.CodeChallengeMethods.Remove(OpenIddictConstants.CodeChallengeMethods.Plain));

                // The password flow serves the login and, as a placeholder request, the sign-up completion; the refresh-token flow renews a session.
                options.AllowPasswordFlow()
                    .AllowRefreshTokenFlow()
                    .AcceptAnonymousClients();

                options.SetAccessTokenLifetime(TokenOptions.AccessTokenLifetime)
                    .SetRefreshTokenLifetime(SessionPolicy.SlidingLifetime)
                    // Spec 0002 Decision 2: rotation is on by default; a consumed token is forgiven for 15 s (an honest
                    // retry or a double submit), after which its reuse revokes the whole family.
                    .SetRefreshTokenReuseLeeway(SessionPolicy.ReuseLeeway)
                    .UseReferenceRefreshTokens()
                    .DisableAccessTokenEncryption()
                    .RegisterAudiences(tokens.Audience);

                // The token endpoint takes JSON, not a form post: swap OpenIddict's form extraction for ours.
                options.RemoveEventHandler(OpenIddictServerAspNetCoreHandlers.ExtractPostRequest<OpenIddictServerEvents.ExtractTokenRequestContext>.Descriptor)
                    .AddEventHandler(JsonLoginRequestHandler.Descriptor)
                    .AddEventHandler(RefreshRequestHandler.Descriptor)
                    .AddEventHandler(SwitchRequestHandler.Descriptor)
                    .AddEventHandler(SignupCompleteRequestHandler.Descriptor)
                    .AddEventHandler(ProviderRequestHandler.Descriptor)
                    .AddEventHandler(SettingsRequestHandler.Descriptor)
                    .AddEventHandler(UnhandledTokenRequestGuard.Descriptor);

                // Spec 0023: while the feature is off, the three endpoints it adds answer as unmapped paths.
                options.AddEventHandler(McpAuthorizationSwitch.Descriptor)
                    .AddEventHandler(McpConfigurationSwitch.Descriptor)
                    .AddEventHandler(McpTokenSwitch.Descriptor)
                    .AddEventHandler(OAuthFormRequestHandler.Descriptor)
                    .AddEventHandler(AgentTokenClientCheck.Descriptor)
                    .AddEventHandler(AgentTokenScopeHandler.Descriptor)
                    .AddEventHandler(AgentNoIdentityTokenHandler.Descriptor)
                    .AddEventHandler(AgentAccessTokenScopeHandler.Descriptor)
                    .AddEventHandler(AgentRefreshScopeCheck.Descriptor)
                    .AddEventHandler(McpMetadataWriter.Descriptor)
                    .AddEventHandler(McpMetadataTrimmer.Descriptor);

                // Spec 0023 → How errors reach the consent URL: the authorization checks, and the diversion of every error before a decision.
                options.RemoveEventHandler(OpenIddictServerHandlers.Authentication.ValidateClientRedirectUri.Descriptor)
                    .AddEventHandler(AgentAuthorizeMethodGuard.Descriptor)
                    .AddEventHandler(AgentClientResolver.Descriptor)
                    .AddEventHandler(AgentRedirectUriValidator.Descriptor)
                    .AddEventHandler(AgentAuthorizationRequestValidator.Descriptor)
                    .AddEventHandler(AgentAuthorizationErrorRedirect.Descriptor);

                // Only anonymous clients exist, so the token endpoint ignores client authentication: without this, an
                // `Authorization: Basic ...` header would be taken as client credentials and fail with invalid_client.
                options.RemoveEventHandler(OpenIddictServerAspNetCoreHandlers.ExtractBasicAuthenticationCredentials<OpenIddictServerEvents.ExtractTokenRequestContext>.Descriptor);

                // ...and cut the token response down to {status, access_token}.
                options.AddEventHandler(LoginResponseShaper.Descriptor);

                // ...and add docs_url to the error answers of these nine paths (spec 0022, B1).
                options.AddEventHandler(DocsUrlResponseHandler.Descriptor);

                // Every sign-in gets a refresh token, and it travels in the auth_rt cookie, never in a body. The
                // authorization that comes with it must not leak into the access token's claim set.
                options.AddEventHandler(RefreshTokenIssuanceHandler.Descriptor)
                    .AddEventHandler(AccessTokenClaimFilter.Descriptor)
                    .AddEventHandler(SessionResponseHandler.Descriptor)
                    // Spec 0008: records a refresh token that is presented again after its leeway, just before OpenIddict revokes the family.
                    .AddEventHandler(RefreshReuseAuditHandler.Descriptor);

                options.AddSigningCertificate(keys.Signing)
                    .AddEncryptionCertificate(keys.Encryption);

                // HTTPS is enforced by the reverse proxy; the container port itself speaks plain HTTP.
                options.UseAspNetCore()
                    .EnableTokenEndpointPassthrough()
                    .EnableAuthorizationEndpointPassthrough()
                    .DisableTransportSecurityRequirement();
            })
            // The company API takes the service's own access tokens as a consumer would: signature against the
            // instance's keys, issuer, audience and expiry. Without AddAudiences a token for another product would pass.
            .AddValidation(options =>
            {
                options.UseLocalServer();
                // The spec takes the token only from the Authorization header; a token in a URL lands in logs.
                options.UseAspNetCore()
                    .DisableAccessTokenExtractionFromQueryString()
                    .DisableAccessTokenExtractionFromBodyForm();
                options.AddAudiences(tokens.Audience);
            })
            // Spec 0011: the client of Google and Microsoft beside the server, in the same host.
            .AddProviderClient(providers, keys);

        services.AddAuthentication(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
        services.AddAuthorization();

        return services;
    }
}
