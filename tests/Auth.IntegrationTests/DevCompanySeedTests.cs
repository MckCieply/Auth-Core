using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Email;
using Auth.Server.Seeding;
using Auth.Server.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

public sealed class DevCompanySeedTests(PostgresFixture postgres, KeyMaterialFixture keys)
{
    private const string UnverifiedEmail = "new@example.com";
    private const string UnverifiedPassword = "Dev-Unverified-Passw0rd";

    private static string UniqueDatabase() => "auth_" + Guid.NewGuid().ToString("N");

    private AuthAppFactory Factory(string? database = null) => new(postgres, keys, database);

    private static AuthAppFactory WithSecondUser(AuthAppFactory factory) => factory
        .WithSetting(DevUserSeeder.UnverifiedEmailKey, UnverifiedEmail)
        .WithSetting(DevUserSeeder.UnverifiedPasswordKey, UnverifiedPassword);

    private static async Task<T> InDbAsync<T>(AuthAppFactory factory, Func<AuthDbContext, Task<T>> work)
    {
        using var scope = factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<AuthDbContext>());
    }

    private static async Task<(string Company, string Role)?> MembershipOfAsync(AuthAppFactory factory, string email)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            return null;
        }

        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var row = await (
            from m in db.Memberships
            join c in db.Companies on m.CompanyId equals c.Id
            join r in db.CompanyRoles on m.RoleId equals r.Id
            where m.UserId == user.Id
            select new { c.Name, RoleName = r.Name })
            .SingleOrDefaultAsync(TestContext.Current.CancellationToken);
        return row is null ? null : (row.Name, row.RoleName);
    }

    private static async Task<List<(string Company, string Role)>> MembershipsOfAsync(AuthAppFactory factory, string email)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email) ?? throw new InvalidOperationException($"No user {email}.");
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var rows = await (
            from m in db.Memberships
            join c in db.Companies on m.CompanyId equals c.Id
            join r in db.CompanyRoles on m.RoleId equals r.Id
            where m.UserId == user.Id
            select new { c.Name, RoleName = r.Name })
            .ToListAsync(TestContext.Current.CancellationToken);
        return [.. rows.Select(r => (r.Name, r.RoleName)).OrderBy(r => r.Name, StringComparer.Ordinal)];
    }

    [Fact]
    public async Task First_seed_user_is_the_admin_of_the_development_company()
    {
        await using var factory = Factory();
        _ = factory.Services;

        Assert.Equal(("Development", "admin"), await MembershipOfAsync(factory, factory.SeedEmail));
        var roles = await InDbAsync(factory, db => db.CompanyRoles.AsNoTracking().OrderBy(r => r.Name).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(["admin", "user"], roles.Select(r => r.Name));   // a copy of the default roles
    }

    [Fact]
    public async Task Company_name_is_a_setting()
    {
        await using var factory = Factory().WithSetting(DevUserSeeder.OrgNameKey, "Acme Dev");
        _ = factory.Services;

        Assert.Equal(("Acme Dev", "admin"), await MembershipOfAsync(factory, factory.SeedEmail));
    }

    [Fact]
    public async Task Second_seed_user_is_a_member_with_a_role_that_does_not_manage_members()
    {
        await using var factory = WithSecondUser(Factory());
        _ = factory.Services;

        Assert.Equal(("Development", "user"), await MembershipOfAsync(factory, UnverifiedEmail));
        using var scope = factory.Services.CreateScope();
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(UnverifiedEmail);
        Assert.False(user!.EmailConfirmed);   // it stays unconfirmed: the verification flow needs one
    }

    [Fact]
    public async Task When_every_default_role_manages_members_the_second_user_gets_an_empty_role_of_its_own()
    {
        await using var factory = WithSecondUser(Factory()).WithManifest("default_roles:\n  owner: [\"*\"]\n");
        _ = factory.Services;

        Assert.Equal(("Development", "member"), await MembershipOfAsync(factory, UnverifiedEmail));
        var member = await InDbAsync(factory, db => db.CompanyRoles.AsNoTracking().SingleAsync(r => r.Name == "member", TestContext.Current.CancellationToken));
        Assert.Empty(member.Permissions);
        Assert.Equal(("Development", "owner"), await MembershipOfAsync(factory, factory.SeedEmail));   // the first user takes a role that manages
    }

    [Fact]
    public async Task Second_seed_user_gets_the_first_role_by_name_that_holds_neither_members_manage_nor_star()   // spec 0008 → Fixes
    {
        await using var factory = WithSecondUser(Factory())
            .WithManifest("permissions: [a:b]\ndefault_roles:\n  owner: [\"*\"]\n  zeta: [a:b]\n  alpha: [a:b]\n");
        _ = factory.Services;

        // The roles are read from the database and ordered by name, not taken in the order of the file: alpha, not zeta.
        Assert.Equal(("Development", "alpha"), await MembershipOfAsync(factory, UnverifiedEmail));
        Assert.Equal(("Development", "owner"), await MembershipOfAsync(factory, factory.SeedEmail));
    }

    [Fact]
    public async Task Second_seed_user_takes_a_role_the_company_has_not_one_the_manifest_names()   // read from the database, not from the manifest
    {
        var database = UniqueDatabase();
        await using var first = Factory(database);
        _ = first.Services;   // the company is made with admin and user

        await using var second = WithSecondUser(Factory(database))
            .WithManifest("permissions: [a:b]\ndefault_roles:\n  boss: [\"*\"]\n  zeta: [a:b]\n");
        _ = second.Services;

        Assert.Equal(("Development", "user"), await MembershipOfAsync(second, UnverifiedEmail));   // zeta is only in the manifest
    }

    [Fact]
    public async Task The_name_order_is_ordinal_so_upper_case_comes_first()
    {
        await using var factory = WithSecondUser(Factory())
            .WithManifest("permissions: [a:b]\ndefault_roles:\n  owner: [\"*\"]\n  alpha: [a:b]\n  Zeta: [a:b]\n");
        _ = factory.Services;

        // Ordinal: 'Z' (U+005A) sorts before 'a' (U+0061), unlike a culture-aware order, which would give alpha.
        Assert.Equal(("Development", "Zeta"), await MembershipOfAsync(factory, UnverifiedEmail));
    }

    [Fact]
    public async Task A_role_that_holds_members_manage_or_star_is_never_the_second_users()
    {
        await using var factory = WithSecondUser(Factory())
            .WithManifest("permissions: [a:b]\ndefault_roles:\n  aaa: [members:manage]\n  bbb: [\"*\"]\n  ccc: [a:b]\n");
        _ = factory.Services;

        Assert.Equal(("Development", "ccc"), await MembershipOfAsync(factory, UnverifiedEmail));
    }

    [Fact]
    public async Task A_restart_changes_nothing()
    {
        var database = UniqueDatabase();
        await using var first = WithSecondUser(Factory(database));
        _ = first.Services;
        await using var second = WithSecondUser(Factory(database));
        _ = second.Services;

        Assert.Equal(1, await InDbAsync(second, db => db.Companies.CountAsync(TestContext.Current.CancellationToken)));
        Assert.Equal(2, await InDbAsync(second, db => db.CompanyRoles.CountAsync(TestContext.Current.CancellationToken)));
        Assert.Equal(2, await InDbAsync(second, db => db.Memberships.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_seed_user_without_a_membership_joins_at_the_next_start()   // development databases made before spec 0005
    {
        var database = UniqueDatabase();
        await using var first = Factory(database);
        _ = first.Services;
        await InDbAsync(first, db => db.Database.ExecuteSqlAsync($"""DELETE FROM "Memberships" """, TestContext.Current.CancellationToken));

        await using var second = Factory(database);
        _ = second.Services;

        Assert.Equal(("Development", "admin"), await MembershipOfAsync(second, second.SeedEmail));
    }

    [Fact]
    public async Task A_new_company_name_adds_a_membership_and_keeps_the_old_one()   // spec 0015: a member of one company may be a member of several
    {
        var database = UniqueDatabase();
        await using var first = Factory(database);
        _ = first.Services;

        await using var second = Factory(database).WithSetting(DevUserSeeder.OrgNameKey, "Elsewhere");
        _ = second.Services;

        Assert.Equal([("Development", "admin"), ("Elsewhere", "admin")], await MembershipsOfAsync(second, second.SeedEmail));
        Assert.Equal(2, await InDbAsync(second, db => db.Companies.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task With_a_second_name_the_first_seed_user_is_admin_of_the_first_and_a_plain_member_of_the_second()   // criterion 30
    {
        await using var factory = Factory().WithSetting(DevUserSeeder.SecondOrgNameKey, "Beta");
        _ = factory.Services;

        Assert.Equal([("Beta", "user"), ("Development", "admin")], await MembershipsOfAsync(factory, factory.SeedEmail));
        var beta = await InDbAsync(factory, db => db.CompanyRoles.AsNoTracking()
            .Where(r => db.Companies.Any(c => c.Id == r.CompanyId && c.Name == "Beta")).OrderBy(r => r.Name).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(["admin", "user"], beta.Select(r => r.Name));   // every default role, as the first company has them
        Assert.Equal(2, await InDbAsync(factory, db => db.Companies.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task Without_the_setting_it_seeds_as_today()   // criterion 30
    {
        await using var factory = Factory();
        _ = factory.Services;

        Assert.Equal([("Development", "admin")], await MembershipsOfAsync(factory, factory.SeedEmail));
        Assert.Equal(1, await InDbAsync(factory, db => db.Companies.CountAsync(TestContext.Current.CancellationToken)));
        Assert.Equal(1, await InDbAsync(factory, db => db.Memberships.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_manifest_without_a_plain_default_role_gives_a_new_empty_member_role()
    {
        var database = UniqueDatabase();
        await using var first = Factory(database).WithSetting(DevUserSeeder.SecondOrgNameKey, "Beta").WithManifest("default_roles:\n  owner: [\"*\"]\n");
        _ = first.Services;

        Assert.Equal([("Beta", "member"), ("Development", "owner")], await MembershipsOfAsync(first, first.SeedEmail));
        var members = await InDbAsync(first, db => db.CompanyRoles.AsNoTracking().Where(r => r.Name == "member").ToListAsync(TestContext.Current.CancellationToken));
        Assert.Empty(Assert.Single(members).Permissions);

        // A restart finds that role again and makes no second one.
        await using var second = Factory(database).WithSetting(DevUserSeeder.SecondOrgNameKey, "Beta").WithManifest("default_roles:\n  owner: [\"*\"]\n");
        _ = second.Services;
        Assert.Equal(1, await InDbAsync(second, db => db.CompanyRoles.CountAsync(r => r.Name == "member", TestContext.Current.CancellationToken)));
        Assert.Equal(2, await InDbAsync(second, db => db.Memberships.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task The_plain_role_is_the_first_default_role_in_the_order_of_the_manifest()
    {
        await using var factory = Factory().WithSetting(DevUserSeeder.SecondOrgNameKey, "Beta")
            .WithManifest("permissions: [a:b]\ndefault_roles:\n  owner: [\"*\"]\n  zeta: [a:b]\n  alpha: [a:b]\n");
        _ = factory.Services;

        // The order of the file, not the order of the names (unlike the unverified user's role): zeta.
        Assert.Equal([("Beta", "zeta"), ("Development", "owner")], await MembershipsOfAsync(factory, factory.SeedEmail));
    }

    [Fact]
    public async Task The_same_name_twice_makes_one_company()
    {
        await using var factory = Factory().WithSetting(DevUserSeeder.SecondOrgNameKey, "Development");
        _ = factory.Services;

        Assert.Equal(1, await InDbAsync(factory, db => db.Companies.CountAsync(TestContext.Current.CancellationToken)));
        Assert.Equal([("Development", "admin")], await MembershipsOfAsync(factory, factory.SeedEmail));
    }

    [Fact]
    public async Task The_same_name_twice_adds_no_plain_role_to_the_one_company()   // teeth for the guard: without it the owner-only manifest gets a member role
    {
        await using var factory = Factory().WithSetting(DevUserSeeder.SecondOrgNameKey, "Development").WithManifest("default_roles:\n  owner: [\"*\"]\n");
        _ = factory.Services;

        var roles = await InDbAsync(factory, db => db.CompanyRoles.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal("owner", Assert.Single(roles).Name);
        Assert.Equal([("Development", "owner")], await MembershipsOfAsync(factory, factory.SeedEmail));
    }

    [Fact]
    public async Task A_restart_with_a_second_company_changes_nothing()
    {
        var database = UniqueDatabase();
        await using var first = WithSecondUser(Factory(database)).WithSetting(DevUserSeeder.SecondOrgNameKey, "Beta");
        _ = first.Services;
        await using var second = WithSecondUser(Factory(database)).WithSetting(DevUserSeeder.SecondOrgNameKey, "Beta");
        _ = second.Services;

        Assert.Equal(2, await InDbAsync(second, db => db.Companies.CountAsync(TestContext.Current.CancellationToken)));
        Assert.Equal(4, await InDbAsync(second, db => db.CompanyRoles.CountAsync(TestContext.Current.CancellationToken)));
        Assert.Equal(3, await InDbAsync(second, db => db.Memberships.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_restart_puts_a_removed_seed_user_back_in_the_second_company()
    {
        var database = UniqueDatabase();
        await using var first = Factory(database).WithSetting(DevUserSeeder.SecondOrgNameKey, "Beta");
        _ = first.Services;
        await InDbAsync(first, db => db.Database.ExecuteSqlAsync(
            $"""DELETE FROM "Memberships" WHERE "CompanyId" IN (SELECT "Id" FROM "Companies" WHERE "Name" = 'Beta')""", TestContext.Current.CancellationToken));
        Assert.Equal([("Development", "admin")], await MembershipsOfAsync(first, first.SeedEmail));

        await using var second = Factory(database).WithSetting(DevUserSeeder.SecondOrgNameKey, "Beta");
        _ = second.Services;

        Assert.Equal([("Beta", "user"), ("Development", "admin")], await MembershipsOfAsync(second, second.SeedEmail));
        Assert.Equal(2, await InDbAsync(second, db => db.Companies.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_restart_puts_a_removed_seed_user_back_in_the_first_company_too()
    {
        var database = UniqueDatabase();
        await using var first = Factory(database).WithSetting(DevUserSeeder.SecondOrgNameKey, "Beta");
        _ = first.Services;
        await InDbAsync(first, db => db.Database.ExecuteSqlAsync(
            $"""DELETE FROM "Memberships" WHERE "CompanyId" IN (SELECT "Id" FROM "Companies" WHERE "Name" = 'Development')""", TestContext.Current.CancellationToken));

        await using var second = Factory(database).WithSetting(DevUserSeeder.SecondOrgNameKey, "Beta");
        _ = second.Services;

        Assert.Equal([("Beta", "user"), ("Development", "admin")], await MembershipsOfAsync(second, second.SeedEmail));
    }

    [Fact]
    public async Task The_unverified_seed_user_is_not_put_in_the_second_company()
    {
        await using var factory = WithSecondUser(Factory()).WithSetting(DevUserSeeder.SecondOrgNameKey, "Beta");
        _ = factory.Services;

        Assert.Equal(("Development", "user"), await MembershipOfAsync(factory, UnverifiedEmail));
        Assert.Equal([("Beta", "user"), ("Development", "admin")], await MembershipsOfAsync(factory, factory.SeedEmail));
    }

    [Fact]
    public async Task A_development_company_named_private_is_an_organization_never_the_personal_space()   // spec 0010: the seeder picks only organizations
    {
        var database = UniqueDatabase();
        await using var first = Factory(database).WithSetting(DevUserSeeder.EmailKey, "").WithSetting(DevUserSeeder.PasswordKey, "");
        _ = first.Services;   // nothing seeded: the database holds only the private account made below
        var (owner, space) = await InDbAsync(first, async db =>
        {
            var user = new ApplicationUser { UserName = "ola@poczta.test", Email = "ola@poczta.test", EmailConfirmed = true };
            db.Users.Add(user);
            var id = PersonalSpaces.Add(db, user.Id, StorableTime.Now(TimeProvider.System));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            return (user.Id, id);
        });

        await using var second = Factory(database).WithSetting(DevUserSeeder.OrgNameKey, PersonalSpaces.Name);
        _ = second.Services;

        Assert.Equal((PersonalSpaces.Name, "admin"), await MembershipOfAsync(second, second.SeedEmail));
        var seeded = await InDbAsync(second, db => db.Companies.AsNoTracking().Where(c => c.Name == PersonalSpaces.Name).OrderBy(c => c.Kind).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal([CompanyKind.Organization, CompanyKind.Personal], seeded.Select(c => c.Kind));
        Assert.Equal(space, seeded.Single(c => c.Kind == CompanyKind.Personal).Id);
        Assert.Equal(1, await InDbAsync(second, db => db.Memberships.CountAsync(m => m.CompanyId == space && m.UserId == owner, TestContext.Current.CancellationToken)));
        Assert.Equal(1, await InDbAsync(second, db => db.Memberships.CountAsync(m => m.CompanyId == space, TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task Production_host_creates_no_company()
    {
        await using var factory = Factory().WithEnvironment("Production");
        _ = factory.Services;

        Assert.Equal(0, await InDbAsync(factory, db => db.Companies.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task Without_seed_users_there_is_no_company()
    {
        await using var factory = Factory().WithSetting(DevUserSeeder.EmailKey, "").WithSetting(DevUserSeeder.PasswordKey, "");
        _ = factory.Services;

        Assert.Equal(0, await InDbAsync(factory, db => db.Companies.CountAsync(TestContext.Current.CancellationToken)));
    }

    private const string MemberEmail = "member@example.com";
    private const string MemberPassword = "Dev-Member-Passw0rd";

    private static AuthAppFactory WithEverySeedUser(AuthAppFactory factory) => WithSecondUser(factory)
        .WithSetting(DevSeedSettings.MemberEmailKey, MemberEmail)
        .WithSetting(DevSeedSettings.MemberPasswordKey, MemberPassword)
        .WithSetting(DevUserSeeder.SecondOrgNameKey, "Beta");

    [Fact]
    public async Task The_opt_in_seeds_the_admin_the_member_the_unverified_user_and_the_second_company_once()   // spec 0022, criterion 16
    {
        var database = UniqueDatabase();
        await using var first = WithEverySeedUser(Factory(database));
        _ = first.CreateClient();
        await using var again = WithEverySeedUser(Factory(database));   // a restart changes nothing
        _ = again.CreateClient();

        Assert.Equal(("Development", "user"), await MembershipOfAsync(again, MemberEmail));   // the plain role of the company
        Assert.Equal(3, await InDbAsync(again, db => db.Users.CountAsync(TestContext.Current.CancellationToken)));
        Assert.Equal(2, await InDbAsync(again, db => db.Companies.CountAsync(TestContext.Current.CancellationToken)));
        Assert.Equal(4, await InDbAsync(again, db => db.Memberships.CountAsync(TestContext.Current.CancellationToken)));   // admin twice, unverified, member

        using var scope = again.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var member = await users.FindByEmailAsync(MemberEmail);
        Assert.NotNull(member);
        Assert.True(member.EmailConfirmed);
        Assert.True(await users.CheckPasswordAsync(member, MemberPassword));
    }

    [Fact]
    public async Task A_member_alone_still_gets_the_development_company()
    {
        await using var host = Factory(UniqueDatabase())
            .WithSetting(DevUserSeeder.EmailKey, "")
            .WithSetting(DevUserSeeder.PasswordKey, "")
            .WithSetting(DevSeedSettings.MemberEmailKey, MemberEmail)
            .WithSetting(DevSeedSettings.MemberPasswordKey, MemberPassword);
        _ = host.CreateClient();

        Assert.Equal(("Development", "user"), await MembershipOfAsync(host, MemberEmail));
    }

    [Fact]
    public async Task Member_keys_without_the_opt_in_seed_nothing()
    {
        await using var host = Factory(UniqueDatabase())
            .WithSetting(DevSeedSettings.EnabledKey, "false")
            .WithSetting(DevSeedSettings.MemberEmailKey, MemberEmail)
            .WithSetting(DevSeedSettings.MemberPasswordKey, MemberPassword);
        _ = host.CreateClient();

        Assert.Null(await MembershipOfAsync(host, MemberEmail));
        Assert.Equal(0, await InDbAsync(host, db => db.Users.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Theory]
    [InlineData("Auth:DevSeed:UnverifiedPassword", "Dev-Unverified-Password", "requires_digit")]
    [InlineData("Auth:DevSeed:MemberPassword", "dev-member-passw0rd", "requires_upper")]
    [InlineData("Auth:DevSeed:MemberPassword", "Ab1", "too_short")]
    public async Task A_seed_password_that_breaks_a_rule_stops_the_start_with_one_message_and_creates_no_account(
        string passwordKey, string password, string rule)
    {
        var database = UniqueDatabase();
        await using var host = Factory(database)
            .WithSetting(DevUserSeeder.UnverifiedEmailKey, UnverifiedEmail)
            .WithSetting(DevUserSeeder.UnverifiedPasswordKey, UnverifiedPassword)
            .WithSetting(DevSeedSettings.MemberEmailKey, MemberEmail)
            .WithSetting(DevSeedSettings.MemberPasswordKey, MemberPassword)
            .WithSetting(passwordKey, password);

        var text = Assert.ThrowsAny<Exception>(() => host.CreateClient()).ToString();

        Assert.Contains($"the password in '{passwordKey}' breaks the rule {rule}", text, StringComparison.Ordinal);
        Assert.DoesNotContain("PasswordRequires", text, StringComparison.Ordinal);
        Assert.DoesNotContain(password, text, StringComparison.Ordinal);
        // A host on the same database that seeds nothing: the valid first user, who comes before the bad one, was not created either.
        await using var reader = Factory(database).WithSetting(DevSeedSettings.EnabledKey, "false");
        _ = reader.CreateClient();
        Assert.Equal(0, await InDbAsync(reader, db => db.Users.CountAsync(TestContext.Current.CancellationToken)));
        Assert.Equal(0, await InDbAsync(reader, db => db.Companies.CountAsync(TestContext.Current.CancellationToken)));
    }
}
