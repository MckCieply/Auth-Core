using System.Security.Claims;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Auth.Server.Sessions;
using Auth.Server.Tenancy;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0023, criterion 20 (guard 1): <c>RefreshEndpoint.ReadSessionAsync</c> refuses a principal with <c>grant_id</c> or a presenter before
/// every other check, even one that carries the four session claims of a real, valid session. The principal is built by hand for the seeded
/// person, so without the guard the same call succeeds (the control test).
/// </summary>
public sealed class RefreshSessionGuardTests(PostgresFixture postgres, KeyMaterialFixture keys) : SessionTestBase(postgres, keys)
{
    [Fact]
    public async Task A_valid_session_principal_passes_the_control()
    {
        var principal = await SessionPrincipalAsync();

        var check = await ReadAsync(principal);

        Assert.Null(check.Failure);
    }

    [Fact]
    public async Task A_principal_with_grant_id_and_all_session_claims_is_refused()
    {
        var principal = await SessionPrincipalAsync();
        ((ClaimsIdentity)principal.Identity!).AddClaim(new Claim(AgentClaims.GrantId, Guid.NewGuid().ToString()));

        var check = await ReadAsync(principal);

        Assert.NotNull(check.Failure);
    }

    [Fact]
    public async Task A_principal_with_a_presenter_is_refused()
    {
        var principal = await SessionPrincipalAsync();
        principal.SetPresenters("k3f9x0q2m7c8v1b6n4z5w8e2");

        var check = await ReadAsync(principal);

        Assert.NotNull(check.Failure);
    }

    [Fact]
    public async Task The_refusal_is_the_unknown_cookie_answer()
    {
        // The guard's answer is SessionCheck.Failed()'s: the same result, with the same scheme and the same invalid_grant property. That
        // result is what OpenIddict renders as 401 {"error":"invalid_grant",...}, which SessionApi.AssertInvalidGrantAsync pins end to end.
        var principal = await SessionPrincipalAsync();
        principal.SetPresenters("x");

        var check = await ReadAsync(principal);

        var refused = Assert.IsType<ForbidHttpResult>(check.Failure);
        var unknown = Assert.IsType<ForbidHttpResult>(SessionCheck.Failed().Failure);
        Assert.Equal(unknown.AuthenticationSchemes, refused.AuthenticationSchemes);
        Assert.Equal(unknown.Properties!.Items, refused.Properties!.Items);
        Assert.Equal("invalid_grant", refused.Properties!.Items[OpenIddict.Server.AspNetCore.OpenIddictServerAspNetCoreConstants.Properties.Error]);
    }

    [Fact]
    public void An_empty_principal_is_not_an_agent() =>
        Assert.False(AgentClaims.IsAgent(new ClaimsPrincipal(new ClaimsIdentity("test"))));

    [Fact]
    public async Task A_person_refresh_token_belongs_to_no_client()
    {
        // The person flows use anonymous clients: the refresh token /auth/login stores has no application, which is what guards 2 and 3
        // read. Task 16 checks the presenter on a real refresh principal (AgentRefreshTests.A_person_refresh_principal_has_no_presenter).
        var session = await SessionApi.LoginAsync(Client, Factory);

        using var scope = Factory.Services.CreateScope();
        var tokens = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
        var stored = await tokens.FindByReferenceIdAsync(session.RefreshToken);

        Assert.NotNull(stored);
        Assert.False(await AgentClaims.IsAgentTokenAsync(tokens, stored, CancellationToken.None));
    }

    private async Task<SessionCheck> ReadAsync(ClaimsPrincipal principal)
    {
        using var scope = Factory.Services.CreateScope();
        var http = new DefaultHttpContext
        {
            RequestServices = new FixedAuthentication(scope.ServiceProvider, principal),
        };

        return await RefreshEndpoint.ReadSessionAsync(
            http,
            scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(),
            scope.ServiceProvider.GetRequiredService<TimeProvider>(),
            scope.ServiceProvider.GetRequiredService<MembershipReader>());
    }

    /// <summary>The claims of a real session of the seeded person: subject, stamp, start and the session's company.</summary>
    private async Task<ClaimsPrincipal> SessionPrincipalAsync()
    {
        using var scope = Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await users.FindByEmailAsync(Factory.SeedEmail))!;
        var space = (await scope.ServiceProvider.GetRequiredService<MembershipReader>().ReadSignInSpaceAsync(user.Id, CancellationToken.None))!;
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();

        var identity = new ClaimsIdentity("test");
        identity.AddClaim(new Claim(OpenIddictConstants.Claims.Subject, user.Id.ToString()));
        identity.AddClaim(new Claim(SessionPolicy.StampClaim, user.SecurityStamp!));
        identity.AddClaim(new Claim(SessionPolicy.StartClaim, now.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture)));
        SessionCompany.Apply(identity, space);
        return new ClaimsPrincipal(identity);
    }

    /// <summary>A service provider whose authentication service answers the given principal for every scheme.</summary>
    private sealed class FixedAuthentication(IServiceProvider inner, ClaimsPrincipal principal) : IServiceProvider, IAuthenticationService
    {
        public object? GetService(Type serviceType) => serviceType == typeof(IAuthenticationService) ? this : inner.GetService(serviceType);

        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) =>
            Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, scheme ?? "test")));

        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();

        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();

        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) =>
            throw new NotSupportedException();

        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
    }
}
