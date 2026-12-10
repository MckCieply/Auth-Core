using System.Text;
using Auth.Server.Tenancy;

namespace Auth.Server.Admin;

/// <summary>
/// <c>Auth.Server.dll validate-manifest &lt;path&gt;</c> (spec 0014): the server's own parser over one file, with no host, no
/// setting, no key and no database, so that the kit's hook can check a manifest with the image of the release. The exit codes are
/// those of <see cref="AdminCli"/>. Every line ends with LF on every platform.
/// </summary>
public static class ValidateManifestCommand
{
    public const string UsageLine = "error: usage: validate-manifest <path>";

    private const string SignupNote =
        "note: sign-up needs Auth:App:FrontendUrls:CompleteSignup (AUTH_FRONTEND_SIGNUP_URL); without it sign-up stays off and /auth/health says Degraded";

    private const string ProviderNote =
        "note: each provider needs its keys and Auth:App:FrontendUrls:ProviderReturn (AUTH_FRONTEND_PROVIDER_URL)";

    private const string KeysNote =
        "note: API keys need Auth:ApiKeys:VerifierSecret (AUTH_API_KEYS_VERIFIER_SECRET) in Auth-Core and the same value in the product backend; without it /auth/health says Degraded and no key works";

    private const string McpNote =
        "note: agents need Auth:Mcp:Resources (AUTH_MCP_RESOURCE) and Auth:App:FrontendUrls:AgentConsent (AUTH_FRONTEND_AGENT_CONSENT_URL) in Auth-Core; without them /auth/health says Degraded and the feature does not exist";

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (args is not [var path] || string.IsNullOrWhiteSpace(path) || path.StartsWith('-') || path.Contains('\0', StringComparison.Ordinal))
        {
            await error.WriteAsync(UsageLine + "\n");
            return AdminCli.UsageError;
        }

        var read = await ManifestFile.ReadAsync(path, cancellationToken);
        switch (read.Failure)
        {
            case ManifestReadFailure.None:
                await output.WriteAsync(Summary(read.Manifest!));
                return AdminCli.Done;
            case ManifestReadFailure.Invalid:
                await error.WriteAsync($"invalid: {read.Error}\n");
                return AdminCli.Refused;
            default:
                await error.WriteAsync($"error: {read.Error}\n");
                return AdminCli.Failed;
        }
    }

    /// <summary>The summary of a valid manifest, one item per line, names as the file has them after the parser's folding.</summary>
    public static string Summary(Manifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var lines = new List<string>
        {
            "valid",
            Line("permissions", string.Join(", ", manifest.Permissions)),
            Line("default_roles", string.Join("; ", manifest.DefaultRoles.Select(r => $"{r.Name} [{string.Join(", ", r.Permissions)}]"))),
            Line("signup", SignupModes.NameOf(manifest.Signup)),
            Line("private_signup", manifest.PrivateSignup
                ? $"{SignupModes.SelfServiceName} [{string.Join(", ", manifest.PrivatePermissions)}]"
                : OrgCreationModes.OffName),
            Line("org_creation", manifest.OrgCreation ? OrgCreationModes.SelfServiceName : OrgCreationModes.OffName),
            Line("providers", manifest.Providers.Count == 0 ? "none" : string.Join(", ", manifest.Providers)),
            Line("api_keys", manifest.ApiKeys.Enabled ? $"on, max_lifetime_days {manifest.ApiKeys.MaxLifetimeDays}" : "off"),
            Line("mcp", manifest.Mcp.Enabled
                ? $"on (self_registration: {OnOff(manifest.Mcp.SelfRegistration)}, dynamic_registration: {OnOff(manifest.Mcp.DynamicRegistration)})"
                : "off"),
        };

        if (manifest.Signup == SignupMode.SelfService || manifest.PrivateSignup)
        {
            lines.Add(SignupNote);
        }

        if (manifest.Providers.Count > 0)
        {
            lines.Add(ProviderNote);
        }

        if (manifest.ApiKeys.Enabled)
        {
            lines.Add(KeysNote);
        }

        if (manifest.Mcp.Enabled)
        {
            lines.Add(McpNote);
        }

        var text = new StringBuilder();
        foreach (var line in lines)
        {
            text.Append(line).Append('\n');
        }

        return text.ToString();
    }

    private static string OnOff(bool on) => on ? "on" : "off";

    private static string Line(string key, string value) => value.Length == 0 ? key + ":" : $"{key}: {value}";
}
