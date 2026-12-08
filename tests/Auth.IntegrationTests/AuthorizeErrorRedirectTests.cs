using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Server;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0023, criterion 12 and Decision 7: before a person decides, every error goes to the consent URL, never to the client. One test per
/// class OpenIddict raises itself, one per class this spec raises.
/// </summary>
public sealed class AuthorizeErrorRedirectTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public void The_handlers_sit_where_the_plan_puts_them()
    {
        var handlers = Factory.Services.GetRequiredService<IOptions<OpenIddictServerOptions>>().Value.Handlers;
        int Order<T>() => handlers.Single(h => h.ServiceDescriptor.ServiceType == typeof(T)).Order;

        Assert.DoesNotContain(handlers, h => h.ServiceDescriptor.ServiceType == typeof(OpenIddictServerHandlers.Authentication.ValidateClientRedirectUri));
        // The guard sits after the switch and before the extraction that reads a POST body, so no body is read for a method it refuses.
        Assert.True(Order<AgentAuthorizeMethodGuard>() < OpenIddict.Server.AspNetCore.OpenIddictServerAspNetCoreHandlers
            .ExtractGetOrPostRequest<OpenIddictServerEvents.ExtractAuthorizationRequestContext>.Descriptor.Order);
        Assert.True(Order<AgentAuthorizeMethodGuard>() > Order<McpAuthorizationSwitch>());
        Assert.True(Order<AgentClientResolver>() < OpenIddictServerHandlers.Authentication.ValidateClientIdParameter.Descriptor.Order);
        Assert.True(Order<AgentClientResolver>() < OpenIddictServerHandlers.Authentication.ValidateAuthentication.Descriptor.Order);
        Assert.Equal(OpenIddictServerHandlers.Authentication.ValidateClientRedirectUri.Descriptor.Order, Order<AgentRedirectUriValidator>());
        Assert.True(handlers.Where(h => h.ContextType == typeof(OpenIddictServerEvents.ValidateAuthorizationRequestContext)
                && h.Type == OpenIddictServerHandlerType.BuiltIn)
            .All(h => h.Order < Order<AgentAuthorizationRequestValidator>()));
        Assert.True(handlers.Where(h => h.ContextType == typeof(OpenIddictServerEvents.ApplyAuthorizationResponseContext)
                && h.Type == OpenIddictServerHandlerType.BuiltIn)
            .All(h => h.Order > Order<AgentAuthorizationErrorRedirect>()));
    }

    [Fact]
    public async Task A_missing_challenge_raised_by_openiddict_goes_to_the_consent_url()
    {
        var client = await RegisterAsync();

        using var response = await AuthorizeAsync(Query(client) with { CodeChallenge = null, CodeChallengeMethod = null });

        Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(response));
    }

    [Fact]
    public async Task Response_type_token_raised_by_openiddict_goes_to_the_consent_url()
    {
        var client = await RegisterAsync();

        using var response = await AuthorizeAsync(Query(client) with { ResponseType = "token" });

        Assert.Equal("unsupported_response_type", AgentFlows.ConsentErrorOf(response));
    }

    [Fact]
    public async Task A_bad_scope_raised_by_this_spec_goes_to_the_consent_url()
    {
        var client = await RegisterAsync();

        using var response = await AuthorizeAsync(Query(client) with { Scope = "members:manage" });

        Assert.Equal("invalid_scope", AgentFlows.ConsentErrorOf(response));
    }

    [Fact]
    public async Task A_bad_resource_raised_by_this_spec_goes_to_the_consent_url()
    {
        var client = await RegisterAsync();

        using var response = await AuthorizeAsync(Query(client) with { Resource = "https://elsewhere.example/mcp" });

        Assert.Equal("invalid_target", AgentFlows.ConsentErrorOf(response));
    }

    [Fact]
    public async Task A_consent_url_with_a_query_gets_the_error_added_to_it()
    {
        Factory.WithSetting(McpSettings.ConsentUrlKey, AuthAppFactory.McpConsentUrl + "?lang=pl");
        var client = await RegisterAsync();

        using var response = await AuthorizeAsync(Query(client) with { Scope = "unknown" });

        Assert.Equal(System.Net.HttpStatusCode.Found, response.StatusCode);
        Assert.Equal(AuthAppFactory.McpConsentUrl + "?lang=pl&error=invalid_scope", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task No_error_answer_sets_a_binding_cookie_or_writes_a_request()
    {
        var client = await RegisterAsync();

        using var response = await AuthorizeAsync(Query(client) with { Scope = "unknown" });

        Assert.Equal("invalid_scope", AgentFlows.ConsentErrorOf(response));
        Assert.Empty(Browser.BindingCookies);
        Assert.Equal(0, await InDbAsync(db => db.PendingAgentRequests.CountAsync(TestContext.Current.CancellationToken)));
    }
}
