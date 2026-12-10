using System.Text;
using Auth.Server.Admin;

namespace Auth.IntegrationTests;

/// <summary>The manifests that the parser refuses, one per reason, with the reason exactly as the activator records it.</summary>
public static class ManifestReasonCases
{
    private const string Roles = "default_roles:\n  admin: [\"*\"]\n";

    public static TheoryData<string, string> Invalid => new()
    {
        { "", "the file is empty" },
        { "default_roles:\n  admin: *r\n", "aliases are not allowed" },
        { "default_roles: &r\n  admin: [\"*\"]\n", "anchors are not allowed" },
        { Roles + "---\n" + Roles, "the file holds more than one document" },
        { "api_keys: true\n" + Roles, "api_keys must be a block with the key 'enabled'" },
        { "api_keys:\n  enabled: 'true'\n" + Roles, "api_keys.enabled must be true or false" },
        { "api_keys:\n  enabled: true\n  max_lifetime_days: 366\n" + Roles, "api_keys.max_lifetime_days must be a whole number from 1 to 365" },
        { "api_keys:\n  enabled: true\n  rotate: true\n" + Roles, "api_keys holds the unknown key 'rotate'" },
        { "api_keys:\n  max_lifetime_days: 30\n" + Roles, "api_keys.enabled is missing" },
        { "permissions: [" + string.Join(", ", Enumerable.Range(0, 501).Select(i => $"p{i}:read")) + "]\n" + Roles, "more than 500 permissions" },
        { "permissions: [Reports]\n" + Roles, "permission 'Reports' must be 1-64 lowercase letters, digits, '_', '-' or ':', starting with a letter" },
        { "permissions: [keys:manage]\n" + Roles, "permission 'keys:manage' is reserved for API keys: list it only with api_keys.enabled: true" },
        { "default_roles: {}\n", "default_roles must hold between 1 and 100 roles" },
        { "default_roles:\n  \" admin\": [\"*\"]\n", "default role name ' admin' is not a valid name" },
        { "default_roles:\n  Admin: [\"*\"]\n  admin: [\"*\"]\n", "default role 'admin' is declared twice (names are compared without regard to case)" },
        { Roles + "  user: [x:read]\n", "default role 'user' holds 'x:read', which is not in the catalog" },
        { "permissions: [a:read]\ndefault_roles:\n  user: [a:read]\n", "at least one default role must hold 'members:manage' or '*', so that the first admin of a company can manage it" },
        { "signup: open\n" + Roles, "signup must be 'invite-only' or 'self-service'" },
        { "org_creation: on\n" + Roles, "org_creation must be 'off' or 'self-service'" },
        { "permissions: [" + string.Join(", ", Enumerable.Range(0, 500).Select(i => $"p{i}:read")) + "]\nprivate:\n  signup: self-service\n  permissions: [" + string.Join(", ", Enumerable.Range(0, 501).Select(i => $"p{i % 500}:read")) + "]\n" + Roles, "private.permissions must hold at most 500 permissions" },
        { "private:\n  signup: self-service\n  permissions: [members:manage]\n" + Roles, "private.permissions may not hold 'members:manage': a private account manages no company" },
        { "permissions: [a:read]\nprivate:\n  signup: self-service\n  permissions: [x:read]\n" + Roles, "private.permissions holds 'x:read', which is not in the catalog" },
        { "providers: [facebook]\n" + Roles, "providers holds 'facebook', which is not one of 'google', 'microsoft', 'github'" },
    };

    public static string Valid => Roles;
}

/// <summary>
/// The golden summaries in Golden/ mirror <c>deploy/auth.yaml</c> and <c>samples/notes-api/auth.yaml</c>: editing either of those
/// files means regenerating its golden file.
/// </summary>
public sealed class ValidateManifestCommandTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("validate-manifest-");

    public void Dispose() => _folder.Delete(recursive: true);

    internal static async Task<(int Exit, string Output, string Error)> RunAsync(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exit = await ValidateManifestCommand.RunAsync(args, output, error, TestContext.Current.CancellationToken);
        return (exit, output.ToString(), error.ToString());
    }

    private string Write(string name, string text)
    {
        var path = Path.Combine(_folder.FullName, name);
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    internal static string RepositoryFile(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Auth-Core.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, relative);
    }

    private static string Golden(string name) =>
        File.ReadAllText(RepositoryFile($"tests/Auth.IntegrationTests/Golden/{name}.txt")).Replace("\r\n", "\n", StringComparison.Ordinal);

    [Theory]
    [InlineData("deploy/auth.yaml", "deploy-auth")]
    [InlineData("samples/notes-api/auth.yaml", "notes-api-auth")]
    [InlineData("tests/Auth.IntegrationTests/Golden/no-permissions.yaml", "no-permissions")]
    [InlineData("tests/Auth.IntegrationTests/Golden/unsorted-and-repeated.yaml", "unsorted-and-repeated")]
    public async Task A_valid_manifest_prints_its_summary_line_for_line(string manifest, string golden)
    {
        var (exit, output, error) = await RunAsync(RepositoryFile(manifest));

        Assert.Equal(AdminCli.Done, exit);
        Assert.Equal(Golden(golden), output);
        Assert.Equal("", error);
        Assert.DoesNotContain("\r", output, StringComparison.Ordinal);
        Assert.DoesNotContain(" \n", output, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(ManifestReasonCases.Invalid), MemberType = typeof(ManifestReasonCases))]
    public async Task Each_reason_of_the_parser_is_exit_1_and_one_invalid_line(string yaml, string reason)
    {
        var (exit, output, error) = await RunAsync(Write("auth.yaml", yaml));

        Assert.Equal(AdminCli.Refused, exit);
        Assert.Equal("", output);
        Assert.Equal($"invalid: {reason}\n", error);
    }

    [Fact]
    public async Task Text_that_is_not_yaml_is_exit_1_with_the_library_message()
    {
        var (exit, output, error) = await RunAsync(Write("auth.yaml", "default_roles: [\n"));

        Assert.Equal(AdminCli.Refused, exit);
        Assert.Equal("", output);
        Assert.StartsWith("invalid: the file is not valid YAML for a manifest: ", error, StringComparison.Ordinal);
        Assert.EndsWith("\n", error, StringComparison.Ordinal);
    }

    private static string Padded(int bytes)
    {
        var valid = ManifestReasonCases.Valid;
        var padding = bytes - valid.Length;
        return valid + "#" + new string('x', padding - 2) + "\n";
    }

    [Fact]
    public async Task Sixty_four_KiB_pass_and_one_byte_more_is_refused()
    {
        var limit = Write("limit.yaml", Padded(65_536));
        var over = Write("over.yaml", Padded(65_537));
        Assert.Equal(65_536, new FileInfo(limit).Length);
        Assert.Equal(65_537, new FileInfo(over).Length);

        Assert.Equal(AdminCli.Done, (await RunAsync(limit)).Exit);
        var (exit, output, error) = await RunAsync(over);
        Assert.Equal(AdminCli.Refused, exit);
        Assert.Equal("", output);
        Assert.Equal("invalid: the file is larger than 65536 bytes\n", error);
    }

    [Fact]
    public async Task A_missing_file_and_a_directory_are_exit_3()
    {
        var missing = await RunAsync(Path.Combine(_folder.FullName, "absent.yaml"));
        var directory = await RunAsync(_folder.FullName);

        Assert.Equal((AdminCli.Failed, "", "error: the file does not exist\n"), missing);
        Assert.Equal((AdminCli.Failed, "", "error: the file does not exist\n"), directory);
    }

    [Fact]
    public async Task A_file_held_open_without_sharing_is_exit_3()
    {
        var path = Write("held.yaml", ManifestReasonCases.Valid);
        await using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var (exit, output, error) = await RunAsync(path);

        // Windows refuses a second open of a file held with FileShare.None; Linux does not enforce it (the case holds there by the
        // lock .NET takes, which refuses the read the same way).
        Assert.Equal(AdminCli.Failed, exit);
        Assert.Equal("", output);
        Assert.Equal("error: the file cannot be read (IOException)\n", error);
    }

    [Theory]
    [InlineData]
    [InlineData("a.yaml", "b.yaml")]
    [InlineData("-x")]
    [InlineData("--help")]
    [InlineData("")]
    public async Task Wrong_arguments_are_exit_2_and_the_usage_line(params string[] args)
    {
        var (exit, output, error) = await RunAsync(args);

        Assert.Equal(AdminCli.UsageError, exit);
        Assert.Equal("", output);
        Assert.Equal("error: usage: validate-manifest <path>\n", error);
    }

    private const string McpNote =
        "note: agents need Auth:Mcp:Resources (AUTH_MCP_RESOURCE) and Auth:App:FrontendUrls:AgentConsent (AUTH_FRONTEND_AGENT_CONSENT_URL) in Auth-Core; without them /auth/health says Degraded and the feature does not exist\n";

    [Theory]
    [InlineData("", "mcp: off\n")]
    [InlineData("mcp:\n  enabled: false\n", "mcp: off\n")]
    [InlineData("mcp:\n  enabled: true\n", "mcp: on (self_registration: on, dynamic_registration: on)\n" + McpNote)]
    [InlineData("mcp:\n  enabled: true\n  self_registration: true\n  dynamic_registration: false\n",
        "mcp: on (self_registration: on, dynamic_registration: off)\n" + McpNote)]
    [InlineData("mcp:\n  enabled: true\n  self_registration: false\n  dynamic_registration: false\n",
        "mcp: on (self_registration: off, dynamic_registration: off)\n" + McpNote)]
    public async Task The_summary_says_whether_agents_are_on_and_which_registrations_are_allowed(string block, string expected)
    {
        var (exit, output, error) = await RunAsync(Write("auth.yaml", ManifestReasonCases.Valid + block));

        Assert.Equal(AdminCli.Done, exit);
        Assert.Equal("", error);
        var lines = output.Split('\n');
        var after = string.Join('\n', lines.SkipWhile(l => !l.StartsWith("api_keys:", StringComparison.Ordinal)).Skip(1));
        Assert.Equal(expected, after);   // the mcp line comes right after api_keys, its note last
    }
}
