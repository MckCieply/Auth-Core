using Auth.IntegrationTests.Infrastructure;
using Auth.Infrastructure.Persistence;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Plan 0023, M2: the lock of a space of either kind, beside the company-only lock that stays as it was.</summary>
public sealed class CompanyLockTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task AcquireSpaceAsync_locks_a_personal_space_and_AcquireAsync_still_does_not()
    {
        await PersonAsync();
        var personal = await InDbAsync(db => db.Companies.Where(c => c.Kind == CompanyKind.Personal).Select(c => c.Id)
            .FirstAsync(TestContext.Current.CancellationToken));

        await InDbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
            Assert.False(await CompanyLock.AcquireAsync(db, personal, TestContext.Current.CancellationToken));
            Assert.True(await CompanyLock.AcquireSpaceAsync(db, personal, TestContext.Current.CancellationToken));
            Assert.False(await CompanyLock.AcquireSpaceAsync(db, Guid.NewGuid(), TestContext.Current.CancellationToken));
            return 0;
        });
    }
}
