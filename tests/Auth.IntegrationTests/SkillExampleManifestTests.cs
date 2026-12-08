using Auth.Server.Tenancy;

namespace Auth.IntegrationTests;

/// <summary>
/// The example manifests of the auth-core-setup skill (spec 0014, "The C# test of the example manifests"): each one passes the
/// server's own reader, and each named file says what its name promises. A plain class: no database, no keys.
/// </summary>
public sealed class SkillExampleManifestTests
{
    private const string Folder = "skills/auth-core-setup/examples";

    public static TheoryData<string> Examples
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var path in Directory.GetFiles(RepositoryFile(Folder), "*.yaml").Order(StringComparer.Ordinal))
            {
                data.Add(Path.GetFileName(path));
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public async Task Every_example_passes_the_servers_reader(string name)
    {
        var result = await ManifestFile.ReadAsync(RepositoryFile($"{Folder}/{name}"), TestContext.Current.CancellationToken);

        Assert.Null(result.Error);
        Assert.NotNull(result.Manifest);
    }

    [Fact]
    public void The_folder_holds_at_least_five_examples()
    {
        Assert.True(Directory.GetFiles(RepositoryFile(Folder), "*.yaml").Length >= 5,
            $"{Folder} must hold at least the five examples of spec 0014's layout");
    }

    [Fact]
    public async Task Invite_only_has_no_sign_up_of_any_kind()
    {
        var manifest = await Read("invite-only.yaml");

        Assert.Equal(SignupMode.InviteOnly, manifest.Signup);
        Assert.False(manifest.PrivateSignup);
        AssertSaysInviteOnly("invite-only.yaml");
    }

    [Fact]
    public async Task Company_self_service_lets_a_company_sign_up()
    {
        var manifest = await Read("company-self-service.yaml");

        Assert.Equal(SignupMode.SelfService, manifest.Signup);
    }

    [Fact]
    public async Task Private_persons_turns_private_sign_up_on()
    {
        var manifest = await Read("private-persons.yaml");

        Assert.True(manifest.PrivateSignup);
        Assert.NotEmpty(manifest.PrivatePermissions);
        Assert.Equal(SignupMode.InviteOnly, manifest.Signup);
        AssertSaysInviteOnly("private-persons.yaml");
    }

    [Fact]
    public async Task Companies_private_and_providers_has_both_sign_ups_and_the_three_buttons()
    {
        var manifest = await Read("companies-private-and-providers.yaml");

        Assert.Equal(SignupMode.SelfService, manifest.Signup);
        Assert.True(manifest.PrivateSignup);
        Assert.Equal(["google", "microsoft", "github"], manifest.Providers);
    }

    [Fact]
    public async Task Several_companies_and_keys_has_org_creation_keys_and_a_role_with_keys_manage()
    {
        var manifest = await Read("several-companies-and-keys.yaml");

        Assert.True(manifest.OrgCreation);
        Assert.True(manifest.ApiKeys.Enabled);
        Assert.Contains(manifest.DefaultRoles, role => role.Permissions.Contains("keys:manage"));
    }

    // InviteOnly is also the default, so the parsed value alone would pass with the key deleted: the file must say it.
    private static void AssertSaysInviteOnly(string name)
    {
        var text = File.ReadAllText(RepositoryFile($"{Folder}/{name}"));
        Assert.Matches(@"(?m)^signup:\s*invite-only\s*$", text);
    }

    private static async Task<Manifest> Read(string name)
    {
        var result = await ManifestFile.ReadAsync(RepositoryFile($"{Folder}/{name}"), TestContext.Current.CancellationToken);
        Assert.True(result.Error is null, $"{name}: {result.Error}");
        return result.Manifest!;
    }

    private static string RepositoryFile(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Auth-Core.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, relative);
    }
}
