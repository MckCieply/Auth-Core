using System.Text.RegularExpressions;
using Auth.Server.ApiKeys;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020, criterion 25: the documents, the gitleaks rule and the secret scan that ship with API keys, read as they are.</summary>
public sealed class ApiKeyDocsTests
{
    private const string KeyPattern = "authcore_[a-z0-9]{16}_[A-Za-z0-9]{43}";

    private static readonly string[] Threats =
    [
        "A leaked key", "Guessing a key", "Replay after revocation", "A key used against another company",
        "A key used on people-only endpoints", "Log exposure", "The verification endpoint as an oracle",
        "A leaked verifier secret", "A flood of refusals", "An operator mistake",
    ];

    private static readonly string[] Commands = ["`create-key`", "`revoke-key`", "`list-keys`"];

    private static readonly string[] Kinds = ["api_key.created", "api_key.revoked", "api_key.expired", "api_key.verification_refused"];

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

    private static string Read(string relative) =>
        File.ReadAllText(RepositoryFile(relative)).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>From the heading line to the next heading of the same level (or the end of the text).</summary>
    private static string Section(string text, string heading)
    {
        var start = text.IndexOf("\n" + heading + "\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"no heading: {heading}");
        var marker = "\n" + heading[..(heading.IndexOf(' ', StringComparison.Ordinal) + 1)];
        var end = text.IndexOf(marker, start + heading.Length + 1, StringComparison.Ordinal);
        return end < 0 ? text[start..] : text[start..end];
    }

    [Fact]
    public void Adr_0005_is_accepted_and_adr_0003_and_the_design_point_to_it()   // spec 0020 → Documents
    {
        Assert.Contains("- **Status:** Accepted", Read("docs/adr/0005-api-keys-verified-by-introspection.md"), StringComparison.Ordinal);
        Assert.Contains("[ADR 0005](0005-api-keys-verified-by-introspection.md)", Read("docs/adr/0003-openiddict-jwt-tokens.md"), StringComparison.Ordinal);
        Assert.Contains("ADR 0005", Read("docs/design.md"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_threat_model_has_the_api_keys_section_with_every_row_the_spec_names()   // spec 0020 → Documents
    {
        var model = Read("docs/security/threat-model.md");
        var section = Section(model, "## API keys");

        Assert.All(Threats, threat => Assert.Contains($"| {threat} |", section, StringComparison.Ordinal));
        Assert.Contains("The audit log: 37 kinds", model, StringComparison.Ordinal);
        Assert.DoesNotContain("33 kinds", model, StringComparison.Ordinal);
        Assert.Contains("POST /auth/keys/verify", Section(model, "## The elements and their boundaries"), StringComparison.Ordinal);
        var cli = Section(model, "## Operator CLI");
        Assert.All(Commands, command => Assert.Contains(command, cli, StringComparison.Ordinal));
        var residual = Section(model, "## Residual risks");
        Assert.Contains("74 to 81 are spec 0020's", residual, StringComparison.Ordinal);
        Assert.Contains("\n81. **", residual, StringComparison.Ordinal);
    }

    [Fact]
    public void The_fastapi_guide_has_the_api_keys_section_before_the_check()   // spec 0020 → Documents
    {
        var guide = Read("docs/integration/python-fastapi.md");
        var section = Section(guide, "## API keys for programs (spec 0020)");

        foreach (var name in new[] { "allow_keys=True", "current_caller", "is_key", "cache_for", "client_ip", "--proxy-headers", "FORWARDED_ALLOW_IPS", "Auth-Core-Verifier", "key_cache", "MCP" })
        {
            Assert.Contains(name, section, StringComparison.Ordinal);
        }

        Assert.True(guide.IndexOf("\n## API keys for programs (spec 0020)\n", StringComparison.Ordinal)
            < guide.IndexOf("\n## Check that it works\n", StringComparison.Ordinal));
    }

    [Fact]
    public void The_operator_page_gives_the_regex_and_every_create_key_runs_with_rm()   // spec 0020 → Operator CLI, The key
    {
        var page = Read("docs/operations/api-keys.md");
        Assert.Contains(KeyPattern, page, StringComparison.Ordinal);

        var runs = new[] { page, Read("docs/deployment/vps.md") }
            .SelectMany(text => text.Split('\n'))
            .Where(line => line.Contains("admin create-key --org", StringComparison.Ordinal))
            .ToList();
        Assert.True(runs.Count >= 2);   // one on the operator page, one in the deployment guide
        Assert.All(runs, line => Assert.Contains("run --rm -T ", line, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("docs/operations/api-keys.md")]
    [InlineData("docs/integration/python-fastapi.md")]
    [InlineData("docs/security/threat-model.md")]
    [InlineData("docs/deployment/vps.md")]
    [InlineData("CHANGELOG.md")]
    [InlineData("README.md")]
    [InlineData("docs/superpowers/specs/0020-api-keys-for-programs.md")]
    [InlineData("docs/superpowers/plans/0020-api-keys-for-programs.md")]
    [InlineData("docs/superpowers/plans/0020-acceptance-map.md")]
    [InlineData("docs/superpowers/specs/0021-api-keys-self-service.md")]
    [InlineData("docs/superpowers/plans/0021-api-keys-self-service.md")]
    [InlineData("docs/superpowers/plans/0021-acceptance-map.md")]
    [InlineData("docs/integration/angular.md")]
    public void No_document_of_the_feature_holds_a_whole_key(string relative)   // spec 0020 → The key
    {
        var text = Read(relative).Replace(KeyPattern, "", StringComparison.Ordinal);   // the regex itself may be quoted

        Assert.DoesNotMatch(new Regex(KeyPattern), text);
    }

    [Fact]
    public void The_gitleaks_rule_keeps_the_default_rules_and_finds_a_new_key()   // spec 0020 → The key; criterion 25
    {
        var config = Read(".gitleaks.toml");

        Assert.Matches(new Regex(@"^\[extend\]\nuseDefault = true$", RegexOptions.Multiline), config);
        Assert.Contains("id = \"authcore-api-key\"", config, StringComparison.Ordinal);
        var pattern = Regex.Match(config, "^regex = '''(.+)'''$", RegexOptions.Multiline).Groups[1].Value;
        Assert.Equal(KeyPattern, pattern);
        Assert.Matches(new Regex("^" + pattern + "$"), ApiKeyFormat.NewKey().Key);
        Assert.DoesNotContain("\r", File.ReadAllText(RepositoryFile(".gitleaks.toml")), StringComparison.Ordinal);
    }

    [Fact]
    public void The_secret_scan_runs_every_call_with_the_configuration_and_tests_it_first()   // criterion 25
    {
        var raw = File.ReadAllText(RepositoryFile("scripts/secret-scan.sh"));
        Assert.DoesNotContain("\r", raw, StringComparison.Ordinal);
        var script = raw;

        Assert.Contains("cp \"$root/.gitleaks.toml\" \"$scratch/ignore/gitleaks.toml\"", script, StringComparison.Ordinal);
        Assert.Contains("FLAGS=(--config /ignore/gitleaks.toml ", script, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(script, Regex.Escape("\"${FLAGS[@]}\"")));   // the self-test and scan()
        Assert.Contains("'\"RuleID\": \"authcore-api-key\"'", script, StringComparison.Ordinal);
        Assert.Contains("'\"RuleID\": \"private-key\"'", script, StringComparison.Ordinal);
        var selfTest = script.IndexOf("\nself_test\n", StringComparison.Ordinal);
        Assert.True(selfTest >= 0 && selfTest < script.IndexOf("\nscan \"the history\"", StringComparison.Ordinal));
    }

    [Fact]
    public void The_changelog_names_the_four_audit_kinds_under_0_5_0()   // spec 0020 → Documents (D27)
    {
        var changelog = Read("CHANGELOG.md");
        var release = Section(changelog, "## 0.5.0 - 2026-12-04");

        Assert.All(Kinds, kind => Assert.Contains($"`{kind}`", release, StringComparison.Ordinal));
        Assert.True(changelog.IndexOf("\n## 0.5.0 - ", StringComparison.Ordinal) < changelog.IndexOf("\n## 0.4.0 - ", StringComparison.Ordinal));
    }

    [Fact]
    public void The_deployment_guide_lists_the_two_settings_and_the_three_commands()   // spec 0020 → Configuration, Documents
    {
        var guide = Read("docs/deployment/vps.md");

        foreach (var text in new[]
                 {
                     "`AUTH_API_KEYS_VERIFIER_SECRET`", "`AUTH_API_KEYS_REFUSALS_PER_MINUTE`", "admin create-key --org", "admin list-keys --org",
                     "admin revoke-key --key", "../operations/api-keys.md", "### API keys for programs (optional)",
                 })
        {
            Assert.Contains(text, guide, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_readme_lists_api_keys_and_qualifies_the_per_call_sentence()   // spec 0020 → Documents
    {
        var readme = Read("README.md");

        Assert.Contains("- **API keys for programs.**", readme, StringComparison.Ordinal);
        Assert.Contains("](docs/operations/api-keys.md)", readme, StringComparison.Ordinal);
        Assert.DoesNotContain("Auth-Core is not in the path of every API call.", readme, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_docs_reads_the_operator_page_and_the_log_holds_the_plans_decisions()   // spec 0020 → Documents
    {
        Assert.Contains("\"docs/operations/api-keys.md\",", Read("scripts/check-docs.py"), StringComparison.Ordinal);
        var log = Read("docs/decisions-log.md");
        Assert.Contains("\n### D14. ", log, StringComparison.Ordinal);
        Assert.Contains("(plan 0020, D", log, StringComparison.Ordinal);
    }
}
