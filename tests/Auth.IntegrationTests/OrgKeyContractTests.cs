using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Auth.Server.Tenancy;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0021, criterion 4: the endpoints work while the verifier secret is unusable (<c>/auth/health</c> says <c>Degraded</c>); every answer
/// is marked <c>no-store</c>; the body limits of spec 0008. The whole class runs with a verifier secret that is too short.
/// </summary>
public sealed class OrgKeyContractTests(PostgresFixture postgres, KeyMaterialFixture keys)
    : OrgKeyTestBase(postgres, keys, verifierSecret: "too-short")
{
    private static void AssertNoStore(HttpResponseMessage response)
    {
        Assert.True(response.Headers.CacheControl?.NoStore, $"{(int)response.StatusCode} without Cache-Control: no-store");
        Assert.Contains("no-cache", response.Headers.Pragma.Select(p => p.Name));
    }

    [Fact]
    public async Task The_three_endpoints_work_while_health_is_degraded()
    {
        Assert.Equal("Degraded", await Client.GetStringAsync("/auth/health", TestContext.Current.CancellationToken));
        var (_, _, session) = await AdminAsync();

        using (var created = await KeysAsync(HttpMethod.Post, KeysPath, session, Body()))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            AssertNoStore(created);
        }

        using (var listed = await KeysAsync(HttpMethod.Get, KeysPath, session))
        {
            Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
            AssertNoStore(listed);
        }

        var id = (await ListAsync(session)).GetProperty("keys")[0].GetProperty("id").GetString()!;
        using var revoked = await KeysAsync(HttpMethod.Delete, KeysPath + "/" + id, session);
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        AssertNoStore(revoked);
    }

    [Fact]
    public async Task Every_error_is_marked_no_store()
    {
        var (company, _, session) = await AdminAsync();
        var (_, _, reader) = await MemberAsync(company, "reader@acme.test", "reports:read");
        var (_, lostRole, lost) = await MemberAsync(company, "lost@acme.test", PermissionCatalog.KeysManage, "reports:read");
        await SetRolePermissionsAsync(lostRole, "reports:read");
        List<HttpResponseMessage> answers =
        [
            await Client.GetAsync(KeysPath, TestContext.Current.CancellationToken),                                  // 401, no token
            await Client.DeleteAsync(KeysPath + "/abcdefghijklmnop", TestContext.Current.CancellationToken),         // 401, no token, DELETE
            await KeysRawAsync(HttpMethod.Post, KeysPath, session, "[]"),                                             // 400 invalid_request
            await KeysAsync(HttpMethod.Post, KeysPath, session, Body("")),                                            // 400 invalid_label
            await KeysAsync(HttpMethod.Post, KeysPath, session with { RefreshToken = null! }, Body()),                // 401 session_required
            await KeysAsync(HttpMethod.Get, KeysPath, reader),                                                        // 403 forbidden
            await KeysAsync(HttpMethod.Delete, KeysPath + "/abcdefghijklmnop", reader),                               // 403 forbidden, DELETE
            await KeysAsync(HttpMethod.Delete, KeysPath + "/abcdefghijklmnop", lost),                                 // 403 permissions_changed, DELETE
            await KeysAsync(HttpMethod.Delete, KeysPath + "/abcdefghijklmnop", session),                              // 404 not_found
            await KeysRawAsync(HttpMethod.Post, KeysPath, session, "{}", "application/json; charset=utf-16"),         // 415
        ];
        await InsertKeysAsync(company, OrgKeyService.ActiveLimit, ApiKeyCommands.Active);
        answers.Add(await KeysAsync(HttpMethod.Post, KeysPath, session, Body()));                                     // 409 key_limit_reached
        Clock.Advance(TimeSpan.FromMinutes(6));
        answers.Add(await KeysAsync(HttpMethod.Post, KeysPath, session, Body()));                                     // 403 confirmation_required

        Assert.Equal(
            [401, 401, 400, 400, 401, 403, 403, 403, 404, 415, 409, 403],
            answers.Select(a => (int)a.StatusCode));
        foreach (var answer in answers)
        {
            AssertNoStore(answer);
            answer.Dispose();
        }
    }

    [Fact]
    public async Task A_body_over_8_KiB_is_invalid_request_and_another_charset_is_415()
    {
        var (_, _, session) = await AdminAsync();
        var before = await WrittenAsync();

        using var large = await KeysAsync(HttpMethod.Post, KeysPath, session, Body(new string('x', 9000)));
        await TenancyApi.AssertErrorAsync(large, HttpStatusCode.BadRequest, TenancyErrors.InvalidRequest);   // not invalid_label: the size is judged first
        AssertNoStore(large);
        using var utf16 = await KeysRawAsync(
            HttpMethod.Post, KeysPath, session, """{"label":"a","permissions":["reports:read"],"days":7}""", "application/json; charset=utf-16");
        await TenancyApi.AssertErrorAsync(utf16, HttpStatusCode.UnsupportedMediaType, TenancyErrors.UnsupportedMediaType);
        AssertNoStore(utf16);

        Assert.Equal(before, await WrittenAsync());

        // Just under the limit the size is not the reason: the label of 8000 characters fails on its own rule (a body of about 8.1 KB).
        using var under = await KeysAsync(HttpMethod.Post, KeysPath, session, Body(new string('x', 8000)));
        await TenancyApi.AssertErrorAsync(under, HttpStatusCode.BadRequest, ApiKeyErrors.InvalidLabel);
        AssertNoStore(under);
    }
}
