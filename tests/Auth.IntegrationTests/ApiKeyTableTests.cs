using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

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
                "CreatedBy:uuid:-:YES",
                "CreatedVia:varchar:8:NO",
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

        Assert.Equal(["c:\"Companies\"", "n:\"AspNetUsers\""], foreign);   // ON DELETE CASCADE, ON DELETE SET NULL
        Assert.Equal(["IX_ApiKeys_CompanyId", "IX_ApiKeys_CreatedBy", "IX_ApiKeys_ExpiresAt", "PK_ApiKeys"], indexes);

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

    [Fact]
    public async Task CreatedVia_has_no_default_and_refuses_another_value()   // spec 0021, criterion 4
    {
        var defaults = await StringsAsync($"""
            SELECT coalesce(column_default, '-') AS "Value" FROM information_schema.columns
            WHERE table_name = 'ApiKeys' AND column_name = 'CreatedVia'
            """);
        Assert.Equal(["-"], defaults);

        var company = await CreateCompanyAsync();
        var row = ApiKeyRows.Make(company);
        var refused = await Assert.ThrowsAnyAsync<Exception>(() => InDbAsync(async db =>
        {
            db.ApiKeys.Add(new ApiKey
            {
                Id = row.Id, CompanyId = row.CompanyId, Label = row.Label, Permissions = row.Permissions, SecretHash = row.SecretHash,
                CreatedAt = row.CreatedAt, ExpiresAt = row.ExpiresAt, CreatedVia = "web",
            });
            return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }));
        Assert.Contains("CK_ApiKeys_CreatedVia", refused.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_migration_gives_rows_of_0_5_0_cli_and_no_creator()   // spec 0021, criterion 4
    {
        var script = InDbAsync(db => Task.FromResult(db.GetService<IMigrator>().GenerateScript(
            fromMigration: "20261204022302_AddApiKeys", toMigration: "AddApiKeyCreator")));
        var sql = await script;

        // The column is added with the default 'cli', so that rows of 0.5.0 get it, and the default is dropped in the same migration.
        Assert.Contains("DEFAULT 'cli'", sql, StringComparison.Ordinal);
        Assert.Contains("DROP DEFAULT", sql, StringComparison.Ordinal);
        Assert.True(
            sql.IndexOf("DEFAULT 'cli'", StringComparison.Ordinal) < sql.IndexOf("DROP DEFAULT", StringComparison.Ordinal),
            sql);
        Assert.Contains("\"CreatedBy\" uuid", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("\"CreatedBy\" uuid NOT NULL", sql, StringComparison.Ordinal);

        // And on real data: a row of 0.5.0 in a scratch database comes out of the migration with 'cli' and no creator.
        await using var scratch = new AuthAppFactory(Postgres, Keys);   // never built: only its connection string is used
        var options = new DbContextOptionsBuilder<AuthDbContext>().UseNpgsql(scratch.ConnectionString).UseOpenIddict().Options;
        var cancellation = TestContext.Current.CancellationToken;
        var companyId = Guid.NewGuid();
        await using var db0 = new AuthDbContext(options);
        await db0.GetService<IMigrator>().MigrateAsync("20261204022302_AddApiKeys", cancellation);
        await db0.Database.ExecuteSqlAsync(
            $"""INSERT INTO "Companies" ("Id", "Name", "CreatedAt") VALUES ({companyId}, 'Old Acme', now())""", cancellation);
        await db0.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "ApiKeys" ("Id", "CompanyId", "Label", "Permissions", "SecretHash", "CreatedAt", "ExpiresAt")
            VALUES ('abcdefghij012345', {companyId}, 'old', ARRAY['reports:read'], decode('00', 'hex'), now(), now() + interval '30 days')
            """,
            cancellation);

        await db0.Database.MigrateAsync(cancellation);

        var migrated = await db0.ApiKeys.AsNoTracking().SingleAsync(cancellation);
        Assert.Equal(ApiKey.ViaCli, migrated.CreatedVia);
        Assert.Null(migrated.CreatedBy);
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
            CreatedVia = ApiKey.ViaCli,
        };
}
