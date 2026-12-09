using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OpenIddict.Abstractions;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 28: the four tables, the widened column and the cascades.</summary>
public sealed class AgentStorageTests(PostgresFixture postgres, KeyMaterialFixture keys) : TenancyTestBase(postgres, keys)
{
    [Theory]
    [InlineData("OpenIddictApplications")]
    [InlineData("AgentClients")]
    public async Task The_client_id_column_holds_512_characters(string table)
    {
        var width = await InDbAsync(db => db.Database
            .SqlQuery<int>($"""SELECT character_maximum_length AS "Value" FROM information_schema.columns WHERE table_name = {table} AND column_name = 'ClientId'""")
            .SingleAsync());

        Assert.Equal(512, width);
    }

    [Fact]
    public async Task The_model_snapshot_agrees_with_the_model()
    {
        // A hand edit of a migration or of the model that leaves them apart would make the next migration carry the difference.
        Assert.False(await InDbAsync(db => Task.FromResult(db.Database.HasPendingModelChanges())));
    }

    [Fact]
    public async Task The_binding_cookie_cleanup_selects_through_an_index_on_the_cookie_label()
    {
        // BindingCookies.CleanUpAsync filters pending requests by CookieLabel on every first arrival that carries a binding cookie.
        var indexed = await InDbAsync(db => db.Database
            .SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM pg_indexes WHERE tablename = 'PendingAgentRequests' AND indexdef LIKE '%("CookieLabel")%'""")
            .SingleAsync());

        Assert.Equal(1, indexed);
    }

    [Fact]
    public async Task A_512_character_client_id_round_trips_through_both_tables()
    {
        var clientId = LongClientId(512);

        var applicationId = await StoredClientAsync(clientId);

        using var scope = Factory.Services.CreateScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var application = await applications.FindByIdAsync(applicationId);
        Assert.Equal(clientId, await applications.GetClientIdAsync(application!));
        Assert.Equal(clientId, await InDbAsync(db => db.AgentClients.Where(c => c.ApplicationId == applicationId).Select(c => c.ClientId).SingleAsync()));
    }

    // The width 100 refuses 513 characters too, so this row cannot tell 512 from 100: the 512 line is pinned by the width test and the
    // 512-character round trip above. It stays as the upper bound of the application table.
    [Fact]
    public async Task A_513_character_client_id_is_refused_by_the_application_table()
    {
        var refused = await Assert.ThrowsAnyAsync<DbUpdateException>(() => StoredClientAsync(LongClientId(513)));

        Assert.Equal(PostgresErrorCodes.StringDataRightTruncation, Assert.IsType<PostgresException>(refused.GetBaseException()).SqlState);
    }

    [Fact]
    public async Task A_513_character_client_id_is_refused_by_the_agent_client_table()
    {
        // The application keeps a short id, so only the AgentClients column is tested.
        var applicationId = await StoredClientAsync();
        await InDbAsync(db => db.AgentClients.Where(c => c.ApplicationId == applicationId).ExecuteDeleteAsync());

        var refused = await Assert.ThrowsAsync<DbUpdateException>(() => InDbAsync(async db =>
        {
            db.AgentClients.Add(new AgentClient
            {
                ApplicationId = applicationId, ClientId = LongClientId(513), Method = AgentClient.MetadataDocument, Name = "Test agent",
                RegisteredAt = DateTimeOffset.UtcNow,
            });
            return await db.SaveChangesAsync();
        }));

        Assert.Equal(PostgresErrorCodes.StringDataRightTruncation, Assert.IsType<PostgresException>(refused.InnerException).SqlState);
    }

    [Fact]
    public async Task A_client_name_holds_its_maximum_and_not_one_more()
    {
        var applicationId = await StoredClientAsync();
        await InDbAsync(db => db.AgentClients.Where(c => c.ApplicationId == applicationId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Name, new string('n', AgentClient.NameMaxLength))));

        var refused = await Assert.ThrowsAsync<PostgresException>(() => InDbAsync(db => db.AgentClients.Where(c => c.ApplicationId == applicationId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Name, new string('n', AgentClient.NameMaxLength + 1)))));

        Assert.Equal(PostgresErrorCodes.StringDataRightTruncation, refused.SqlState);
    }

    [Fact]
    public async Task A_grant_goes_with_its_company_its_account_and_its_authorization()
    {
        var company = await CreateCompanyAsync("Acme");
        var userId = await AddMemberAsync(company, "a@example.com", "user");
        var first = await StoredGrantAsync(userId, company);
        var second = await StoredGrantAsync(userId, company);
        var third = await StoredGrantAsync(userId, company);

        await InDbAsync(async db =>
        {
            var authorizations = Factory.Services.CreateScope().ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>();
            await authorizations.DeleteAsync((await authorizations.FindByIdAsync(first.AuthorizationId))!);
            return 0;
        });
        Assert.False(await InDbAsync(db => db.AgentGrants.AnyAsync(g => g.Id == first.Id)));

        await InDbAsync(db => db.Companies.Where(c => c.Id == company).ExecuteDeleteAsync());
        Assert.False(await InDbAsync(db => db.AgentGrants.AnyAsync(g => g.Id == second.Id || g.Id == third.Id)));
    }

    [Fact]
    public async Task A_grant_goes_with_its_account()
    {
        var company = await CreateCompanyAsync("Acme");
        var userId = await AddMemberAsync(company, "a@example.com", "user");
        var grant = await StoredGrantAsync(userId, company);

        await InDbAsync(db => db.Users.Where(u => u.Id == userId).ExecuteDeleteAsync());

        Assert.False(await InDbAsync(db => db.AgentGrants.AnyAsync(g => g.Id == grant.Id)));
    }

    [Fact]
    public async Task An_application_with_a_grant_cannot_be_deleted_under_it()
    {
        var company = await CreateCompanyAsync("Acme");
        var userId = await AddMemberAsync(company, "a@example.com", "user");
        var grant = await StoredGrantAsync(userId, company);

        // AgentGrants.ApplicationId is restrict: the pruner deletes a client only after its grants are gone.
        var refused = await Assert.ThrowsAsync<PostgresException>(() => InDbAsync(db =>
            db.Database.ExecuteSqlRawAsync("DELETE FROM \"OpenIddictApplications\" WHERE \"Id\" = {0}", grant.ApplicationId)));

        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, refused.SqlState);
    }

    [Fact]
    public async Task The_partial_unique_index_allows_an_unredeemed_grant_beside_a_live_one()
    {
        var company = await CreateCompanyAsync("Acme");
        var userId = await AddMemberAsync(company, "a@example.com", "user");
        var live = await StoredGrantAsync(userId, company, firstUsed: true);

        var fresh = await StoredGrantAsync(userId, company, firstUsed: false, applicationId: live.ApplicationId);
        var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() =>
            StoredGrantAsync(userId, company, firstUsed: true, applicationId: live.ApplicationId));

        Assert.NotEqual(live.Id, fresh.Id);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(duplicate.InnerException).SqlState);
    }

    [Theory]
    [InlineData("Method", "nobody")]
    [InlineData("RevokedReason", "because")]
    public async Task The_check_constraints_refuse_an_unknown_value(string column, string value)
    {
        var company = await CreateCompanyAsync("Acme");
        var userId = await AddMemberAsync(company, "a@example.com", "user");
        var grant = await StoredGrantAsync(userId, company);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => InDbAsync(db => column == "Method"
            ? db.Database.ExecuteSqlAsync($"""UPDATE "AgentClients" SET "Method" = {value} WHERE "ApplicationId" = {grant.ApplicationId}""")
            : db.Database.ExecuteSqlAsync($"""UPDATE "AgentGrants" SET "RevokedReason" = {value} WHERE "Id" = {grant.Id}""")));

        Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
    }

    /// <summary>A metadata-document URL of exactly <paramref name="length"/> characters.</summary>
    private static string LongClientId(int length) => "https://agent.example/" + new string('a', length - "https://agent.example/".Length);

    /// <summary>An application and its AgentClients row, written through the OpenIddict manager and the DbContext; returns the application id.</summary>
    private async Task<string> StoredClientAsync(string? clientId = null)
    {
        using var scope = Factory.Services.CreateScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();

        clientId ??= "c" + Guid.NewGuid().ToString("N")[..23];
        var application = await applications.CreateAsync(new OpenIddictApplicationDescriptor
        {
            ClientId = clientId, ClientType = OpenIddictConstants.ClientTypes.Public, ConsentType = OpenIddictConstants.ConsentTypes.Explicit,
        });
        var applicationId = (await applications.GetIdAsync(application))!;
        db.AgentClients.Add(new AgentClient
        {
            ApplicationId = applicationId, ClientId = clientId, Method = AgentClient.Dynamic, Name = "Test agent",
            RegisteredAt = DateTimeOffset.UtcNow, RegisteredFrom = "203.0.113.7/32",
        });
        await db.SaveChangesAsync();
        return applicationId;
    }

    /// <summary>An application, its AgentClients row, a permanent authorization and a grant, written straight to the tables.</summary>
    private async Task<AgentGrant> StoredGrantAsync(Guid userId, Guid companyId, bool firstUsed = false, string? applicationId = null)
    {
        applicationId ??= await StoredClientAsync();

        using var scope = Factory.Services.CreateScope();
        var authorizations = scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();

        var authorization = await authorizations.CreateAsync(new OpenIddictAuthorizationDescriptor
        {
            ApplicationId = applicationId, Subject = userId.ToString(), Status = OpenIddictConstants.Statuses.Valid,
            Type = OpenIddictConstants.AuthorizationTypes.Permanent, CreationDate = DateTimeOffset.UtcNow,
        });
        var now = DateTimeOffset.UtcNow;
        var grant = new AgentGrant
        {
            Id = Guid.NewGuid(), AuthorizationId = (await authorizations.GetIdAsync(authorization))!, UserId = userId, CompanyId = companyId,
            MembershipJoinedAt = now, ApplicationId = applicationId, Resource = AuthAppFactory.McpResource, Permissions = ["reports:read"],
            SecurityStamp = "stamp", CreatedAt = now, ExpiresAt = now.AddDays(90), RefreshExpiresAt = now.AddDays(14),
            FirstUsedAt = firstUsed ? now : null,
        };
        db.AgentGrants.Add(grant);
        await db.SaveChangesAsync();
        return grant;
    }
}
