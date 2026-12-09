using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 28: a 0.6.0 database takes the migration and keeps what it holds.</summary>
public sealed class UpgradeToAgentAuthorizationTests(PostgresFixture postgres, KeyMaterialFixture keys)
{
    private const string LastMigrationOf060 = "20261206132311_AddApiKeyCreator";

    [Fact]
    public async Task Rows_made_before_the_migration_are_unchanged_and_the_live_grant_index_is_partial()
    {
        await using var factory = new AuthAppFactory(postgres, keys);   // never built: only its connection string is used
        var options = new DbContextOptionsBuilder<AuthDbContext>().UseNpgsql(factory.ConnectionString).UseOpenIddict().Options;
        var cancellation = TestContext.Current.CancellationToken;
        var company = Guid.NewGuid();
        var clientId = new string('k', 100);   // the old column's full width

        await using (var old = new AuthDbContext(options))
        {
            await old.GetService<IMigrator>().MigrateAsync(LastMigrationOf060, cancellation);
            await old.Database.ExecuteSqlAsync(
                $"""INSERT INTO "Companies" ("Id", "Name", "CreatedAt") VALUES ({company}, 'Acme', now())""", cancellation);
            await old.Database.ExecuteSqlAsync(
                $"""INSERT INTO "OpenIddictApplications" ("Id", "ClientId", "ClientType", "RedirectUris") VALUES ('app-1', {clientId}, 'public', '["https://app.example/cb"]')""",
                cancellation);
        }

        await using (var upgraded = new AuthDbContext(options))
        {
            await upgraded.Database.MigrateAsync(cancellation);

            Assert.Equal("Acme", await upgraded.Companies.Where(c => c.Id == company).Select(c => c.Name).SingleAsync(cancellation));
            var row = await upgraded.Database
                .SqlQuery<string>($"""SELECT "ClientId" || '|' || "ClientType" || '|' || "RedirectUris" AS "Value" FROM "OpenIddictApplications" WHERE "Id" = 'app-1'""")
                .SingleAsync(cancellation);
            Assert.Equal(clientId + "|public|[\"https://app.example/cb\"]", row);

            // The partial unique index of Decision 22 exists with its predicate (a model without HasFilter makes a plain unique index).
            var definition = await upgraded.Database
                .SqlQuery<string>($"""SELECT indexdef AS "Value" FROM pg_indexes WHERE tablename = 'AgentGrants' AND indexdef LIKE 'CREATE UNIQUE INDEX%' AND indexdef LIKE '%"UserId"%'""")
                .SingleAsync(cancellation);
            Assert.Contains("WHERE ((\"RevokedAt\" IS NULL) AND (\"FirstUsedAt\" IS NOT NULL))", definition, StringComparison.Ordinal);
        }
    }
}
