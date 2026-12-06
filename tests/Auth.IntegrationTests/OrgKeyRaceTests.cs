using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Audit;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0021, criterion 10: a change that commits while a creation (or a revocation) waits for the company lock is judged after the lock.
/// The test holds the lock, sends the request, waits until it queues, commits the change with the release, and reads the answer.
/// </summary>
public sealed class OrgKeyRaceTests(PostgresFixture postgres, KeyMaterialFixture keys) : OrgKeyTestBase(postgres, keys)
{
    /// <summary>A company with a <c>*</c> admin, and a member holding <c>keys:manage</c> and <c>reports:read</c>, signed in now.</summary>
    private async Task<(Guid Company, Guid UserId, Guid RoleId, SessionApi.Session Session)> ManagerAsync()
    {
        var (company, _, _) = await AdminAsync();
        var (user, role, session) = await MemberAsync(company, "keys@acme.test", PermissionCatalog.KeysManage, "reports:read");
        return (company, user, role, session);
    }

    private async Task<HttpResponseMessage> SendWhileAsync(Guid company, Func<Task<HttpResponseMessage>> send, Func<HeldLock, Task> change)
    {
        await using var held = await HeldLock.CompanyAsync(Factory, company);
        var pending = send();
        await HeldLock.WaitForWaitersAsync(Factory, 1, pending);
        await change(held);
        await held.ReleaseAsync();
        return await pending.WaitAsync(HeldLock.AnswerBound, TestContext.Current.CancellationToken);
    }

    private Task<HttpResponseMessage> CreateWhileAsync(Guid company, SessionApi.Session session, Func<HeldLock, Task> change) =>
        SendWhileAsync(company, () => KeysAsync(HttpMethod.Post, KeysPath, session, Body(permissions: ["reports:read"])), change);

    private async Task AssertNothingCreatedAsync(string before)
    {
        Assert.Equal(before, await WrittenAsync());
        Assert.Empty(await AuditAsync(AuditKinds.ApiKeyCreated));
    }

    [Fact]
    public async Task The_callers_removal_is_permissions_changed()
    {
        var (company, user, _, session) = await ManagerAsync();
        var before = await WrittenAsync();

        using var response = await CreateWhileAsync(company, session, held => held.DeleteMembershipAsync(user, company));

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, TenancyErrors.PermissionsChanged);
        await AssertNothingCreatedAsync(before);
    }

    [Fact]
    public async Task A_role_that_loses_keys_manage_is_permissions_changed()
    {
        var (company, _, role, session) = await ManagerAsync();
        var before = await WrittenAsync();

        using var response = await CreateWhileAsync(company, session, held => held.SetRolePermissionsAsync(role, "reports:read"));

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, TenancyErrors.PermissionsChanged);
        await AssertNothingCreatedAsync(before);
    }

    [Fact]
    public async Task A_role_that_loses_a_requested_permission_is_permission_not_held()
    {
        var (company, _, role, session) = await ManagerAsync();
        var before = await WrittenAsync();

        using var response = await CreateWhileAsync(company, session, held => held.SetRolePermissionsAsync(role, PermissionCatalog.KeysManage));

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, TenancyErrors.PermissionNotHeld);
        await AssertNothingCreatedAsync(before);
    }

    [Fact]
    public async Task The_companys_deletion_is_not_found()
    {
        var (company, _, _, session) = await ManagerAsync();
        var before = await WrittenAsync();

        using var response = await CreateWhileAsync(company, session, held => held.DeleteCompanyAsync(company));

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.NotFound, TenancyErrors.NotFound);
        await AssertNothingCreatedAsync(before);
    }

    [Fact]
    public async Task A_sign_out_of_the_session_is_session_required()
    {
        var (company, _, _, session) = await ManagerAsync();

        using var response = await CreateWhileAsync(company, session, async _ =>
        {
            var logout = SessionApi.Logout(Client, session.RefreshToken);
            HttpResponseMessage done;
            try
            {
                done = await logout.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            }
            catch (TimeoutException)
            {
                Assert.Fail("The sign-out waits for the company lock: stop and report.");
                return;
            }

            using var finished = done;
            Assert.True(done.IsSuccessStatusCode, ((int)done.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture));
        });

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Unauthorized, TenancyErrors.SessionRequired);
        // the sign-out writes its own audit rows: compare the keys, and that no api_key.created row appeared
        Assert.Equal(0, await InDbAsync(db => db.ApiKeys.CountAsync(TestContext.Current.CancellationToken)));
        Assert.Empty(await AuditAsync(AuditKinds.ApiKeyCreated));
    }

    [Fact]
    public async Task A_removal_and_a_new_join_of_the_caller_is_session_required()
    {
        var (company, user, _, session) = await ManagerAsync();
        var before = await WrittenAsync();

        using var response = await CreateWhileAsync(company, session, async held => Assert.Equal(1, await held.RemakeMembershipAsync(user, company)));

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Unauthorized, TenancyErrors.SessionRequired);
        await AssertNothingCreatedAsync(before);
    }

    [Fact]
    public async Task The_end_of_the_window_is_confirmation_required()
    {
        var (company, _, _, session) = await ManagerAsync();
        var before = await WrittenAsync();

        using var response = await CreateWhileAsync(company, session, _ =>
        {
            Clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));   // the access token lives 10 minutes: still valid
            return Task.CompletedTask;
        });

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, TenancyErrors.ConfirmationRequired);
        await AssertNothingCreatedAsync(before);
    }

    [Fact]
    public async Task The_companys_deletion_while_a_revocation_waits_is_not_found()
    {
        var (company, _, _, session) = await ManagerAsync();
        var id = (await InsertKeysAsync(company, 1, Auth.Server.ApiKeys.ApiKeyCommands.Active))[0];
        var before = (await AuditAsync()).Count;   // the key goes with its company by cascade: only the audit rows can show a write

        using var response = await SendWhileAsync(
            company, () => KeysAsync(HttpMethod.Delete, KeysPath + "/" + id, session), held => held.DeleteCompanyAsync(company));

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.NotFound, TenancyErrors.NotFound);
        Assert.Equal(before, (await AuditAsync()).Count);
        Assert.Empty(await AuditAsync(AuditKinds.ApiKeyRevoked));
    }
}
