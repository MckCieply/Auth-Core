using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → Storage: the table <c>ApiKeys</c> as the migration makes it.</summary>
public sealed class ApiKeyTableTests(PostgresFixture postgres, KeyMaterialFixture keys) : TenancyTestBase(postgres, keys)
{
    private Task<List<string>> StringsAsync(FormattableString sql) =>
        InDbAsync(db => db.Database.SqlQuery<string>(sql).ToListAsync(TestContext.Current.CancellationToken));

    [Fact]
    public async Task The_migration_makes_the_table()
    {
        var columns = await StringsAsync(
            $"""
            SELECT column_name || ':' || udt_name || ':' || coalesce(character_maximum_length::text, '-') || ':' || is_nullable AS "Value"
            FROM information_schema.columns WHERE table_name = 'ApiKeys' ORDER BY column_name
            """);

        Assert.Equal(
            [
                "CompanyId:uuid:-:NO",
                "CreatedAt:timestamptz:-:NO",
                "ExpiresAt:timestamptz:-:NO",
                "ExpiryRecordedAt:timestamptz:-:YES",
                "Id:varchar:16:NO",
                "Label:varchar:100:NO",
                "Permissions:_text:-:NO",
                "RevokedAt:timestamptz:-:YES",
                "SecretHash:bytea:-:NO",
            ],
            columns);
    }

    [Fact]
    public async Task The_keys_go_with_their_company()
    {
        var foreign = await StringsAsync(
            $"""
            SELECT confdeltype::text || ':' || confrelid::regclass::text AS "Value"
            FROM pg_constraint WHERE conrelid = '"ApiKeys"'::regclass AND contype = 'f'
            """);
        var indexes = await StringsAsync($"""SELECT indexname AS "Value" FROM pg_indexes WHERE tablename = 'ApiKeys' ORDER BY indexname""");

        Assert.Equal(["c:\"Companies\""], foreign);   // ON DELETE CASCADE
        Assert.Equal(["IX_ApiKeys_CompanyId", "IX_ApiKeys_ExpiresAt", "PK_ApiKeys"], indexes);

        var companyId = await CreateCompanyAsync();
        var key = ApiKeyRows.Make(companyId);
        await InDbAsync(async db =>
        {
            db.ApiKeys.Add(key);
            return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });
        await InDbAsync(db => db.Companies.Where(c => c.Id == companyId).ExecuteDeleteAsync(TestContext.Current.CancellationToken));

        Assert.Equal(0, await InDbAsync(db => db.ApiKeys.CountAsync(k => k.Id == key.Id, TestContext.Current.CancellationToken)));
    }
}

/// <summary>A row of <c>ApiKeys</c> made directly, for the tests that need one without the CLI.</summary>
public static class ApiKeyRows
{
    public static ApiKey Make(Guid companyId, string[]? permissions = null, DateTimeOffset? expiresAt = null) =>
        new()
        {
            Id = Auth.Server.ApiKeys.ApiKeyFormat.NewKey().Id,
            CompanyId = companyId,
            Label = "nightly import",
            Permissions = permissions ?? ["reports:read"],
            SecretHash = new byte[32],
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = expiresAt ?? DateTimeOffset.UtcNow.AddDays(30),
        };
}
