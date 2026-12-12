using Auth.Infrastructure;
using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.Server.Account;
using Auth.Server.Agents;
using Auth.Server.ApiKeys;
using Auth.Server.Admin;
using Auth.Server.Api;
using Auth.Server.Audit;
using Auth.Server.Email;
using Auth.Server.Health;
using Auth.Server.Keys;
using Auth.Server.Lockout;
using Auth.Server.Login;
using Auth.Server.Network;
using Auth.Server.Providers;
using Auth.Server.RateLimiting;
using Auth.Server.Seeding;
using Auth.Server.Sessions;
using Auth.Server.Signup;
using Auth.Server.Tenancy;
using Auth.Server.Testing;
using Auth.Server.Tokens;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

// The container's health check runs the same binary too, and first: one request to the server's own health path, with no host.
if (args is [HealthProbe.Argument])
{
    return await HealthProbe.RunAsync(Environment.GetEnvironmentVariable, Console.Error);
}

// The operator's commands run the same binary without the host: no listener, no background service, no key material.
if (args is ["admin", .. var adminArguments])
{
    return await AdminCli.RunAsync(adminArguments, Console.Out, Console.Error);
}

// The kit's manifest check runs the same binary without the host: the server's own parser over one file (spec 0014).
if (args is ["validate-manifest", .. var manifestArguments])
{
    return await ValidateManifestCommand.RunAsync(manifestArguments, Console.Out, Console.Error);
}

var builder = WebApplication.CreateBuilder(args);
builder.Services.CapOpenIddictLogging();
// Spec 0022, C2: the seed's guards come first, so a host with a seed value outside Development stops with the seed's message even
// without key files, a database or an issuer.
var devSeed = DevSeedSettings.Load(builder.Configuration, builder.Environment);
builder.Services.AddSingleton(devSeed);
// No Server header (spec 0008). Only a live stack shows it: the test server never sends one.
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

// Fail fast on missing or broken key material, before anything else is built.
var keys = KeyMaterialLoader.LoadAll(builder.Configuration);
builder.Services.AddSingleton(keys);
// Fail fast on missing or invalid mail settings too.
builder.Services.AddSingleton(MailSettingsLoader.Load(builder.Configuration, builder.Environment.IsDevelopment()));
// Spec 0011: the providers' settings. A bad value stops the start naming its key; a missing one only leaves its provider unoffered.
var providerSettings = ProviderSettings.Load(builder.Configuration, builder.Environment.IsDevelopment());
builder.Services.AddSingleton(providerSettings);
// Spec 0012: the Development-only testing endpoint; set elsewhere it stops the start naming its key.
var testingSettings = TestingSettings.Load(builder.Configuration, builder.Environment.IsDevelopment());
// Fail fast on a bad proxy list, a bad rate limit or a bad audit retention, naming the key (spec 0008).
var proxies = ProxySettings.Load(builder.Configuration);
builder.Services.AddSingleton(proxies);
builder.Services.AddSingleton(RateLimitSettings.Load(builder.Configuration));
builder.Services.AddSingleton(CompanyLimitSettings.Load(builder.Configuration));
builder.Services.AddSingleton(AuditSettings.Load(builder.Configuration));
// Spec 0020: the refusal limit of API keys is read at start, like the limits above; the verifier secret only while keys are on.
builder.Services.AddSingleton(ApiKeySettings.Load(builder.Configuration));
builder.Services.AddSingleton<ApiKeyFeature>();
builder.Services.AddSingleton<McpFeature>();
builder.Services.AddScoped<ConsentService>();
builder.Services.AddScoped<ConsentIssuer>();
builder.Services.AddScoped<AgentGrantCheck>();
builder.Services.AddScoped<AgentGrantPruner>();
MetadataHttpClient.Add(builder.Services);
builder.Services.AddSingleton<ClientMetadataFetcher>();
builder.Services.AddSingleton<ClientMetadataFlights>();
builder.Services.AddScoped<ClientMetadataResolver>();
builder.Services.AddSingleton<ApiKeyLimits>();
builder.Services.AddScoped<IApiKeyStore, ApiKeyStore>();
builder.Services.AddScoped<ApiKeyVerifier>();
builder.Services.AddSingleton<SlidingWindowLimiter>();
builder.Services.AddSingleton<RateLimitAudit>();
// JSON property names are snake_case (spec 0005 → General rules). The bodies written before are unaffected: their
// property names already are.
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower);
builder.Services.AddHealthChecks()
    .AddCheck<ManifestHealthCheck>("manifest")
    .AddCheck<SignupHealthCheck>("signup")
    .AddCheck<ProviderHealthCheck>("providers")
    .AddCheck<ApiKeyHealthCheck>("api_keys")
    .AddCheck<McpHealthCheck>("mcp");
// Nothing of Auth-Core uses Data Protection, and the production container's file system is read-only: keys stay in memory.
builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
builder.Services.AddAuthOpenApi();
builder.Services.AddTenancy(builder.Configuration, builder.Environment.ContentRootPath);
builder.Services.AddAuthPersistence(builder.Configuration);
// OpenIddict takes its clock from DI; tests replace this registration to move time.
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddAuthOpenIddict(builder.Configuration, keys, providerSettings, builder.Environment.IsDevelopment());
builder.Services.AddSingleton<TokenPruner>();
builder.Services.AddSingleton<LockoutPruner>();
builder.Services.AddSingleton<AuditPruner>();
builder.Services.AddSingleton<ApiKeyExpiryRecorder>();
builder.Services.AddSingleton<LoginStreakStore>();
builder.Services.AddSingleton<MailRequestStore>();
builder.Services.AddSingleton<MailDispatchSignal>();
builder.Services.AddSingleton<MailNotices>();
builder.Services.AddSingleton<MailDispatcher>();
builder.Services.AddSingleton<EmailPruner>();
builder.Services.AddSingleton<MailComposer>();
builder.Services.AddSingleton<SignupGate>();
builder.Services.AddSingleton<ProviderCatalog>();
builder.Services.AddSingleton<AccountsWithoutSpaceCleanup>();
builder.Services.AddScoped<SignupService>();
builder.Services.AddSingleton<IMailTransport, SmtpMailTransport>();
builder.Services.AddSingleton<DecoyPasswordHash>();
builder.Services.AddHostedService<TokenPruningService>();
builder.Services.AddHostedService<LockoutPruningService>();
builder.Services.AddHostedService<AuditPruningService>();
builder.Services.AddHostedService<AgentGrantPruningService>();
builder.Services.AddHostedService<MailDispatchService>();
builder.Services.AddHostedService<EmailPruningService>();
builder.Services.AddHostedService<ApiKeyExpiryService>();

var app = builder.Build();

// Made now, not by the first login with an unknown email, which would then take twice as long as the next one.
_ = app.Services.GetRequiredService<DecoyPasswordHash>();

if (app.Configuration.GetValue<bool>("Auth:Database:MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Database.MigrateAsync();
}

// Which manifest is active: the product's file, or the last valid one. Never a reason to stop.
await app.Services.GetRequiredService<ManifestActivator>().ActivateAsync(app.Lifetime.ApplicationStopping);
// Spec 0020: with keys on, a missing verifier secret is a warning at start, not at the first request.
app.Services.GetRequiredService<ApiKeyFeature>().Start();
// Spec 0023: read once, now that the manifest is active; a broken configuration is a warning here and Degraded on the health check.
app.Services.GetRequiredService<McpFeature>().Start();

// A manifest that asks for self-service sign-up without the completion address leaves it off: say so (spec 0009).
app.Services.GetRequiredService<SignupGate>().WarnIfMissingAddress();

// A provider the manifest lists without its keys or the return address is not offered: say so, naming the keys, never their values (spec 0011).
app.Services.GetRequiredService<ProviderCatalog>().WarnAtStart();

// No account is left without a space (spec 0010): the accounts an earlier version left without a company are deleted, once, before the
// development seeder and the first request.
await app.Services.GetRequiredService<AccountsWithoutSpaceCleanup>().RunAsync(app.Lifetime.ApplicationStopping);

await DevUserSeeder.SeedAsync(app.Services, app.Lifetime.ApplicationStopping);

// The outermost handler and the headers come first: whatever the pipeline answers, a 404, a 429 or an exception included, has
// them. Routing comes right after them: called here, it is not put in front of them by WebApplication, so that an exception of
// the route matcher is answered by the handler too. Then the client address (the rate limiter and the audit log are about it),
// the CORS of the five OAuth paths (its preflight is answered before the limiter) and the limiter, then the JSON charset guard: all
// before authentication, because login is answered inside it.
app.UseErrorHandling();
app.UseSecurityHeaders();
app.UseRouting();
app.UseClientAddress(proxies);
app.UseMiddleware<McpCorsMiddleware>();
app.UseMiddleware<RateLimitMiddleware>();
app.UseJsonCharsetGuard();
// Spec 0011, Amendment A2: a provider's callback is read with the scheme and host of the return address, before OpenIddict's client judges it.
app.UseProviderCallbackOrigin(providerSettings);
app.UseAuthentication();
app.UseAuthorization();

app.MapAccountApi();
app.MapTenancyApi();
app.MapSignupApi();
app.MapProviderApi();
app.MapSettingsApi();
// Spec 0020 and spec 0021: mapped only while the feature is on, so that off it is an unmapped path in every respect (the manifest is read once, above).
if (app.Services.GetRequiredService<ApiKeyFeature>().Enabled)
{
    app.MapApiKeyApi();
    app.MapOrgKeyApi();
}
// Spec 0023: the register path exists only while the feature is on and registration is dynamic; otherwise it is an unmapped path.
var mcp = app.Services.GetRequiredService<McpFeature>();
if (mcp.Enabled && mcp.Option.DynamicRegistration)
{
    app.MapPost(McpPaths.Register, RegistrationEndpoint.HandleAsync)
        .WithTags("Agents")
        .WithDescription(
            "Dynamic client registration (RFC 7591) for an agent, anonymous, a JSON body of at most 8 KiB (spec 0023). Mapped only while "
            + "MCP authorization is on and registration is dynamic. The answers are OAuth's own error shape. Exists only when the manifest turns AI agents on (mcp.enabled).")
        .ReadsJson<RegistrationRequest>()
        .Produces<RegistrationResponse>(StatusCodes.Status201Created)
        .ProducesOAuthError(StatusCodes.Status400BadRequest, AgentErrors.InvalidRedirectUri, AgentErrors.InvalidClientMetadata)
        .ProducesOAuthError(StatusCodes.Status429TooManyRequests, "too_many_attempts")
        .ProducesOAuthError(StatusCodes.Status503ServiceUnavailable, AgentErrors.TemporarilyUnavailable);
}
if (mcp.Enabled)
{
    app.MapGet(McpPaths.Authorize, AuthorizeEndpoint.HandleAsync).ExcludeFromDescription();
    // HandleAsync takes only the HttpContext and makes no database call of its own (AgentSignInResult does, under its own token); the injected token is a discard on purpose.
    app.MapPost(McpPaths.Token, (HttpContext http, CancellationToken _) => AgentTokenEndpoint.HandleAsync(http)).ExcludeFromDescription();
    app.MapConsentApi();
    app.MapAgentGrants();
}
if (testingSettings.WindowEndpoint)
{
    app.MapTestingApi();
}

app.MapAuthOpenApi();

app.Run();
return 0;

public partial class Program;
