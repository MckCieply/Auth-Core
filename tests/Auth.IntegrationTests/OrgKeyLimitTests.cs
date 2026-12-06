using System.Net;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0021, criterion 12: at most 100 active keys per company, counted under the company lock, whoever made them.</summary>
public sealed class OrgKeyLimitTests(PostgresFixture postgres, KeyMaterialFixture keys) : OrgKeyTestBase(postgres, keys)
{
    private Task<int> ActiveAsync(Guid company)
    {
        var now = Clock.GetUtcNow();
        return InDbAsync(db => db.ApiKeys.CountAsync(
            k => k.CompanyId == company && k.RevokedAt == null && k.ExpiresAt > now, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_hundred_and_first_active_key_is_refused()
    {
        var (company, adminId, session) = await AdminAsync();
        await InsertKeysAsync(company, 60, ApiKeyCommands.Active);
        await InsertKeysAsync(company, 40, ApiKeyCommands.Active, ApiKey.ViaApi, adminId);
        var before = await WrittenAsync();

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session, Body());

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Conflict, ApiKeyErrors.KeyLimitReached);
        Assert.Equal(before, await WrittenAsync());
    }

    [Fact]
    public async Task Revoked_and_expired_keys_do_not_count()
    {
        var (company, _, session) = await AdminAsync();
        await InsertKeysAsync(company, 99, ApiKeyCommands.Active);
        await InsertKeysAsync(company, 5, ApiKeyCommands.Revoked);
        await InsertKeysAsync(company, 5, ApiKeyCommands.Expired);

        using (var hundredth = await KeysAsync(HttpMethod.Post, KeysPath, session, Body()))
        {
            Assert.Equal(HttpStatusCode.Created, hundredth.StatusCode);
        }

        using var next = await KeysAsync(HttpMethod.Post, KeysPath, session, Body());
        await TenancyApi.AssertErrorAsync(next, HttpStatusCode.Conflict, ApiKeyErrors.KeyLimitReached);
    }

    [Fact]
    public async Task Another_companys_keys_do_not_count()
    {
        var (company, _, session) = await AdminAsync();
        var other = await CreateCompanyAsync("Other");
        await InsertKeysAsync(other, 100, ApiKeyCommands.Active);

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session, Body());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(100, await ActiveAsync(other));
        Assert.Equal(1, await ActiveAsync(company));
    }

    [Fact]
    public async Task Two_creations_at_99_give_one_key()
    {
        var (company, _, session) = await AdminAsync();
        await InsertKeysAsync(company, 99, ApiKeyCommands.Active);

        await using var held = await HeldLock.CompanyAsync(Factory, company);
        var first = KeysAsync(HttpMethod.Post, KeysPath, session, Body("first"));
        var second = KeysAsync(HttpMethod.Post, KeysPath, session, Body("second"));
        await HeldLock.WaitForWaitersAsync(Factory, 2, first, second);
        await held.ReleaseAsync();

        using var a = await first.WaitAsync(HeldLock.AnswerBound, TestContext.Current.CancellationToken);
        using var b = await second.WaitAsync(HeldLock.AnswerBound, TestContext.Current.CancellationToken);
        Assert.Equal(
            [HttpStatusCode.Created, HttpStatusCode.Conflict],
            new[] { a.StatusCode, b.StatusCode }.Order());
        Assert.Equal(100, await ActiveAsync(company));
    }
}
