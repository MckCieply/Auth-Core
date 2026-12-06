using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0021 → Creating a key needs the window of spec 0012 (criterion 11, Decision 16).</summary>
public sealed class OrgKeyConfirmationTests(PostgresFixture postgres, KeyMaterialFixture keys) : OrgKeyTestBase(postgres, keys)
{
    [Fact]
    public async Task Without_the_refresh_cookie_it_is_session_required()
    {
        var (_, _, session) = await AdminAsync();
        var before = await WrittenAsync();

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session with { RefreshToken = null! }, Body());

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Unauthorized, TenancyErrors.SessionRequired);
        Assert.Equal(before, await WrittenAsync());
    }

    [Fact]
    public async Task The_cookie_of_a_session_in_another_company_is_session_required()
    {
        var (_, adminId, session) = await AdminAsync();
        var other = await CreateCompanyAsync("Other");
        await AddMembershipAsync(adminId, other, "admin");
        var elsewhere = await SessionApi.SwitchOk(Client, session.RefreshToken, other);
        var before = await WrittenAsync();

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session with { RefreshToken = elsewhere.RefreshToken }, Body());

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Unauthorized, TenancyErrors.SessionRequired);
        Assert.Equal(before, await WrittenAsync());
    }

    [Fact]
    public async Task The_cookie_of_a_session_in_the_personal_space_is_session_required()
    {
        var (company, adminId, session) = await AdminAsync();
        await AddPersonalSpaceAsync(adminId);
        var space = await InDbAsync(db => db.Memberships.Where(m => m.UserId == adminId && m.CompanyId != company)
            .Select(m => m.CompanyId).SingleAsync(TestContext.Current.CancellationToken));
        var personal = await SessionApi.SwitchOk(Client, session.RefreshToken, space);
        var before = await WrittenAsync();

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session with { RefreshToken = personal.RefreshToken }, Body());

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Unauthorized, TenancyErrors.SessionRequired);
        Assert.Equal(before, await WrittenAsync());
    }

    [Fact]
    public async Task The_window_of_the_sign_in_ends_after_five_minutes_and_a_confirmation_opens_it_again()
    {
        var (_, _, session) = await AdminAsync();

        Clock.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        using (var inside = await KeysAsync(HttpMethod.Post, KeysPath, session, Body("inside")))
        {
            Assert.Equal(HttpStatusCode.Created, inside.StatusCode);
        }

        Clock.Advance(TimeSpan.FromSeconds(2));
        var before = await WrittenAsync();
        using (var after = await KeysAsync(HttpMethod.Post, KeysPath, session, Body("after")))
        {
            await TenancyApi.AssertErrorAsync(after, HttpStatusCode.Forbidden, TenancyErrors.ConfirmationRequired);
        }

        Assert.Equal(before, await WrittenAsync());

        using (var confirmed = await SettingsApi.Confirm(Client, session, new { password = UserPassword }))
        {
            Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
        }

        using var again = await KeysAsync(HttpMethod.Post, KeysPath, session, Body("again"));
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
    }

    [Fact]
    public async Task A_closed_window_is_refused_before_the_company_lock_is_asked_for()
    {
        var (company, _, session) = await AdminAsync();
        Clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        var before = await WrittenAsync();

        await using var held = await HeldLock.CompanyAsync(Factory, company);
        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session, Body());   // answers while the lock is still held

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, TenancyErrors.ConfirmationRequired);
        await held.ReleaseAsync();
        Assert.Equal(before, await WrittenAsync());
    }

    [Fact]
    public async Task A_bad_label_without_the_refresh_cookie_is_invalid_label()   // the body is judged before the session
    {
        var (_, _, session) = await AdminAsync();

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session with { RefreshToken = null! }, Body(label: ""));

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.BadRequest, ApiKeyErrors.InvalidLabel);
    }

    [Fact]
    public async Task A_bad_label_with_a_closed_window_is_invalid_label()
    {
        var (_, _, session) = await AdminAsync();
        Clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session, Body(label: ""));

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.BadRequest, ApiKeyErrors.InvalidLabel);
    }

    [Fact]
    public async Task A_bad_shape_without_the_refresh_cookie_is_invalid_request()
    {
        var (_, _, session) = await AdminAsync();

        using var response = await KeysRawAsync(HttpMethod.Post, KeysPath, session with { RefreshToken = null! }, "[]");

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.BadRequest, TenancyErrors.InvalidRequest);
    }
}
