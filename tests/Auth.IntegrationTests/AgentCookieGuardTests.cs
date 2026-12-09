using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Account;
using Auth.Server.Api;
using Auth.Server.Audit;
using Auth.Server.Email;
using Auth.Server.Sessions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0023, criterion 20 (guards 2 and 3): a refresh token that belongs to a client is no session of this device, and a logout with it
/// ends nothing. The endpoints that read the session of this device answer an agent's cookie as no cookie.
/// </summary>
public sealed class AgentCookieGuardTests(PostgresFixture postgres, KeyMaterialFixture keys) : SessionTestBase(postgres, keys)
{
    private sealed record StoredToken(string Reference, string TokenId, string AuthorizationId);

    [Fact]
    public async Task The_device_session_finder_finds_a_client_less_token_the_control()
    {
        var stored = await StoredRefreshTokenAsync(withClient: false);

        Assert.NotNull(await FindAsync(stored.Reference));
    }

    [Fact]
    public async Task The_device_session_finder_refuses_a_token_of_a_client()
    {
        var stored = await StoredRefreshTokenAsync(withClient: true);

        Assert.Null(await FindAsync(stored.Reference));
    }

    public static TheoryData<string, string, bool> SessionReaders => new()
    {
        { "GET", OrgEndpoints.MePath, false },
        { "POST", AccountConfirmEndpoint.Path, true },
    };

    [Fact]
    public async Task A_confirmation_with_the_persons_own_cookie_opens_a_window_the_control()
    {
        var session = await SessionApi.LoginAsync(Client, Factory);

        var (status, _) = await SendAsync("POST", AccountConfirmEndpoint.Path, password: true, session.AccessToken, cookie: session.RefreshToken);

        Assert.Equal(204, status);
    }

    [Theory]
    [MemberData(nameof(SessionReaders))]
    public async Task An_endpoint_answers_an_agent_cookie_as_no_cookie(string method, string path, bool password)
    {
        // The cookie is a real session's refresh token (real payload, so only the guard stands between it and the session), re-owned by a client.
        var session = await SessionApi.LoginAsync(Client, Factory);
        await GiveToClientAsync(session.RefreshToken);

        var without = await SendAsync(method, path, password, session.AccessToken, cookie: null);
        var withAgent = await SendAsync(method, path, password, session.AccessToken, cookie: session.RefreshToken);

        Assert.Equal(without, withAgent);
    }

    [Fact]
    public async Task A_confirmation_with_an_agent_cookie_opens_no_window()
    {
        var session = await SessionApi.LoginAsync(Client, Factory);
        var tokenId = await GiveToClientAsync(session.RefreshToken);
        var before = await ConfirmedUntilAsync(tokenId);
        Clock.Advance(TimeSpan.FromMinutes(1));   // a confirmation would move the end of the window; the guard leaves it where login put it

        var (status, _) = await SendAsync("POST", AccountConfirmEndpoint.Path, password: true, session.AccessToken, cookie: session.RefreshToken);

        Assert.Equal(401, status);
        Assert.NotNull(before);
        Assert.Equal(before, await ConfirmedUntilAsync(tokenId));
    }

    private async Task<DateTimeOffset?> ConfirmedUntilAsync(string tokenId)
    {
        using var scope = Factory.Services.CreateScope();
        var read = await DeviceSessions.ReadAsync(
            scope.ServiceProvider.GetRequiredService<AuthDbContext>(), tokenId, await SeedUserIdAsync(), DateTimeOffset.UtcNow, CancellationToken.None);
        return read?.ConfirmedUntil;
    }

    [Fact]
    public async Task A_logout_with_an_agent_cookie_ends_nothing_and_records_nothing()
    {
        var agent = await StoredRefreshTokenAsync(withClient: true);
        var rowsBefore = await InDbAsync(db => db.AuditEvents.CountAsync(e => e.Kind == AuditKinds.Logout));

        using var response = await SessionApi.Logout(Client, agent.Reference);
        using var unknown = await SessionApi.Logout(Client, "unknown-refresh-token");

        Assert.Equal(System.Net.HttpStatusCode.NoContent, response.StatusCode);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith(RefreshCookie.Name + "=;", StringComparison.Ordinal));
        // Guard 3's contract is "as for an unknown cookie": the whole answer, not only the status and the cookie prefix.
        Assert.Equal(unknown.StatusCode, response.StatusCode);
        Assert.Equal(await unknown.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(unknown.Headers.GetValues("Set-Cookie"), response.Headers.GetValues("Set-Cookie"));
        Assert.Equal(unknown.Headers.CacheControl?.ToString(), response.Headers.CacheControl?.ToString());
        using var scope = Factory.Services.CreateScope();
        var authorizations = scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>();
        var authorization = await authorizations.FindByIdAsync(agent.AuthorizationId);
        Assert.True(await authorizations.HasStatusAsync(authorization!, OpenIddictConstants.Statuses.Valid));
        Assert.Equal(rowsBefore, await InDbAsync(db => db.AuditEvents.CountAsync(e => e.Kind == AuditKinds.Logout)));
    }

    private async Task<T> InDbAsync<T>(Func<AuthDbContext, Task<T>> work)
    {
        using var scope = Factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AuthDbContext>());
    }

    /// <summary>Makes the stored refresh token of a real login belong to a client (an application), keeping its payload and its authorization.</summary>
    private async Task<string> GiveToClientAsync(string reference)
    {
        using var scope = Factory.Services.CreateScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var tokens = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();

        var application = await applications.CreateAsync(new OpenIddictApplicationDescriptor
        {
            ClientId = "c" + Guid.NewGuid().ToString("N")[..23], ClientType = OpenIddictConstants.ClientTypes.Public,
        });
        var token = (await tokens.FindByReferenceIdAsync(reference))!;
        var descriptor = new OpenIddictTokenDescriptor();
        await tokens.PopulateAsync(descriptor, token);
        descriptor.ApplicationId = await applications.GetIdAsync(application);
        await tokens.UpdateAsync(token, descriptor);

        return (await tokens.GetIdAsync(token))!;
    }

    private async Task<Guid> SeedUserIdAsync()
    {
        using var scope = Factory.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(Factory.SeedEmail))!.Id;
    }

    /// <summary>A valid refresh token of the seeded person under a permanent authorization; of a client when <paramref name="withClient"/>.</summary>
    private async Task<StoredToken> StoredRefreshTokenAsync(bool withClient)
    {
        var userId = await SeedUserIdAsync();
        using var scope = Factory.Services.CreateScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var authorizations = scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>();
        var tokens = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
        var now = DateTimeOffset.UtcNow;

        string? applicationId = null;
        if (withClient)
        {
            var application = await applications.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = "c" + Guid.NewGuid().ToString("N")[..23], ClientType = OpenIddictConstants.ClientTypes.Public,
            });
            applicationId = await applications.GetIdAsync(application);
        }

        var authorization = await authorizations.CreateAsync(new OpenIddictAuthorizationDescriptor
        {
            ApplicationId = applicationId, Subject = userId.ToString(), Status = OpenIddictConstants.Statuses.Valid,
            Type = OpenIddictConstants.AuthorizationTypes.Permanent, CreationDate = now,
        });
        var authorizationId = (await authorizations.GetIdAsync(authorization))!;

        var reference = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var token = await tokens.CreateAsync(new OpenIddictTokenDescriptor
        {
            ApplicationId = applicationId, AuthorizationId = authorizationId, Subject = userId.ToString(),
            Type = OpenIddictConstants.TokenTypeIdentifiers.RefreshToken, Status = OpenIddictConstants.Statuses.Valid,
            CreationDate = now, ExpirationDate = now.AddDays(14), ReferenceId = reference,
        });

        return new StoredToken(reference, (await tokens.GetIdAsync(token))!, authorizationId);
    }

    private async Task<DeviceSession?> FindAsync(string reference)
    {
        var userId = await SeedUserIdAsync();
        using var scope = Factory.Services.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.Headers.Cookie = $"{RefreshCookie.Name}={reference}";

        return await DeviceSessions.FindAsync(
            http,
            scope.ServiceProvider.GetRequiredService<AuthDbContext>(),
            scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>(),
            userId,
            StorableTime.Now(scope.ServiceProvider.GetRequiredService<TimeProvider>()),
            CancellationToken.None);
    }

    private async Task<(int Status, string Body)> SendAsync(string method, string path, bool password, string accessToken, string? cookie)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
        if (cookie is not null)
        {
            request.Headers.TryAddWithoutValidation("Cookie", $"{RefreshCookie.Name}={cookie}");
        }

        if (password)
        {
            request.Content = new StringContent($$"""{"password":"{{Factory.SeedPassword}}"}""", Encoding.UTF8, "application/json");
        }

        using var response = await Client.SendAsync(request);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }
}
