using Auth.Server.Tenancy;
using static Auth.IntegrationTests.Infrastructure.DocsFiles;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 33: the documents that ship with MCP authorization, read as they are.</summary>
public sealed class McpDocsTests
{
    private static readonly string[] Endpoints =
    [
        "GET /.well-known/oauth-authorization-server/auth", "GET /.well-known/openid-configuration/auth",
        "GET /auth/.well-known/openid-configuration", "GET /.well-known/oauth-protected-resource/mcp",
        "POST /auth/oauth/register", "GET /auth/oauth/authorize", "POST /auth/oauth/token",
        "GET /auth/oauth/requests/{handle}", "POST /auth/oauth/requests/{handle}/approve", "POST /auth/oauth/requests/{handle}/deny",
        "GET /auth/account/agents", "DELETE /auth/account/agents/{id}", "GET /auth/org/agents", "DELETE /auth/org/agents/{id}",
    ];

    private static readonly string[] Settings =
    [
        "`Auth:Mcp:Resources`", "`AUTH_MCP_RESOURCE`", "`Auth:App:FrontendUrls:AgentConsent`", "`AUTH_FRONTEND_AGENT_CONSENT_URL`",
        "`Auth:RateLimit:Register:PermitPerMinute`",
    ];

    private static readonly string[] ManifestKeys = ["`enabled`", "`self_registration`", "`dynamic_registration`"];

    private static readonly string[] Routes =
    [
        "`/mcp`", "`/.well-known/oauth-protected-resource/mcp`", "`/.well-known/oauth-authorization-server/auth`",
        "`/.well-known/openid-configuration/auth`",
    ];

    private static readonly string[] Commands = ["`add-client`", "`list-clients`", "`block-client`", "`unblock-client`"];

    private static readonly string[] Kinds =
    [
        "agent_client.added", "agent_client.blocked", "agent_client.unblocked", "agent.consent_granted", "agent.consent_denied",
        "agent.grant_revoked",
    ];

    private static readonly string[] Threats =
    [
        "Consent phishing: a look-alike client name (\"Notes official\") tricks the person",
        "Consent phishing by a sent authorization link",
        "Open redirect through a registered redirect URI",
        "Request-handle replay",
        "CSRF on the approval API",
        "Script in the consumer app's page (XSS) connects an agent",
        "Code injection or interception",
        "Token audience confusion between products",
        "Privilege growth after a role change",
        "A blocked or revoked client keeps live tokens",
        "Flow confusion between person and agent tokens",
        "Registration endpoint as a spam target",
        "Server-side request forgery through a metadata-document URL",
        "A malicious program on the person's computer receives a loopback redirect",
        "Cross-origin reading of OAuth answers",
        "Who connected or disconnected an agent",
    ];

    private static readonly string[] NewDocuments =
    [
        "docs/integration/mcp.md", "docs/operations/mcp.md", "docs/adr/0006-agent-consent-in-the-consumer-app.md",
    ];

    [Fact]
    public void Adr_0006_is_accepted_and_adr_0002_points_to_it()   // spec 0023 → Documents
    {
        var adr = Read("docs/adr/0006-agent-consent-in-the-consumer-app.md");

        Assert.StartsWith("# ADR 0006 — ", adr, StringComparison.Ordinal);
        Assert.Contains("- **Status:** Accepted", adr, StringComparison.Ordinal);
        foreach (var name in new[] { "D56", "auth_ar_", "approval=", "consent URL" })
        {
            Assert.Contains(name, adr, StringComparison.Ordinal);
        }

        Assert.Contains("[ADR 0006](0006-agent-consent-in-the-consumer-app.md)", Read("docs/adr/0002-headless-rest-api.md"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_integration_guide_names_every_endpoint_and_the_rules_of_an_mcp_server()   // criterion 33
    {
        var guide = Read("docs/integration/mcp.md");

        Assert.StartsWith("# Protect an MCP server with Auth-Core\n", guide, StringComparison.Ordinal);
        Assert.All(Endpoints, endpoint => Assert.Contains(endpoint, guide, StringComparison.Ordinal));
        Assert.All(Routes, route => Assert.Contains(route, guide, StringComparison.Ordinal));
        foreach (var name in new[]
        {
            "`Auth:Mcp:Resources`", "`AUTH_MCP_RESOURCE`", "`Auth:App:FrontendUrls:AgentConsent`", "`AUTH_FRONTEND_AGENT_CONSENT_URL`",
            "WWW-Authenticate", "resource_metadata", "insufficient_scope", "invalid_client", "MCP Inspector",
            "passthrough", "PKCE", "S256", "`aud`", "grant_id", "Mcp-Method", "scripts/dev-stack.sh up", "samples/notes-web/compose.yml",
        })
        {
            Assert.Contains(name, guide, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_operations_page_names_the_settings_routes_commands_and_kinds()   // criterion 33
    {
        var page = Read("docs/operations/mcp.md");

        Assert.All(Settings, setting => Assert.Contains(setting, page, StringComparison.Ordinal));
        Assert.All(ManifestKeys, key => Assert.Contains(key, page, StringComparison.Ordinal));
        Assert.All(Routes, route => Assert.Contains(route, page, StringComparison.Ordinal));
        Assert.All(Commands, command => Assert.Contains(command, page, StringComparison.Ordinal));
        Assert.All(Kinds, kind => Assert.Contains(kind, page, StringComparison.Ordinal));
        Assert.Contains("10 minutes", page, StringComparison.Ordinal);
        Assert.Contains("residual risk 90", page, StringComparison.Ordinal);
        Assert.Contains("Degraded", page, StringComparison.Ordinal);
        foreach (var name in new[]
        {
            "--client", "--host", "--redirect-uri", "--blocked", "error: invalid_request", "error: loopback_host", "error: single_label_host", "nothing removed", "unblocked; still covered by", "error: not_found",
            "`ended`", "`too_many_attempts`",
        })
        {
            Assert.Contains(name, page, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_manifest_examples_of_the_operations_page_pass_the_servers_parser_and_mean_what_they_say()   // criterion 33
    {
        var page = Read("docs/operations/mcp.md");
        var baseManifest = Read("skills/auth-core-setup/examples/invite-only.yaml");
        var blocks = System.Text.RegularExpressions.Regex.Matches(page, "^ *```yaml\n( *mcp:\n.*?)^ *```", System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.Multiline)
            .Select(m => System.Text.RegularExpressions.Regex.Replace(m.Groups[1].Value, "^ {3}", "", System.Text.RegularExpressions.RegexOptions.Multiline)).ToList();

        Assert.Equal(2, blocks.Count);
        var first = ManifestParser.Parse(baseManifest + "\n" + blocks[0]);
        var all = first.Manifest;
        Assert.True(all is not null, first.Error);
        Assert.True(all.Mcp.Enabled && all.Mcp.SelfRegistration && all.Mcp.DynamicRegistration);
        var operatorOnly = ManifestParser.Parse(baseManifest + "\n" + blocks[1]).Manifest;
        Assert.NotNull(operatorOnly);
        Assert.True(operatorOnly.Mcp.Enabled);
        Assert.False(operatorOnly.Mcp.SelfRegistration);
        Assert.False(operatorOnly.Mcp.DynamicRegistration);

        var alone = ManifestParser.Parse(baseManifest + "\nmcp:\n  enabled: true\n  self_registration: false\n");
        Assert.Null(alone.Manifest);
        Assert.Contains("mcp.dynamic_registration: true needs mcp.self_registration", alone.Error, StringComparison.Ordinal);
        Assert.Contains("mcp.dynamic_registration: true needs mcp.self_registration", page, StringComparison.Ordinal);
    }

    [Fact]
    public void The_angular_guide_has_the_agent_consent_section()   // criterion 33
    {
        var section = Section(Read("docs/integration/angular.md"), "## Agent consent screen (spec 0023)");

        foreach (var name in new[]
        {
            "/connect-agent", "GET /auth/oauth/requests/{handle}", "POST /auth/oauth/requests/{handle}/approve",
            "POST /auth/oauth/requests/{handle}/deny", "GET /auth/account/agents", "DELETE /auth/account/agents/{id}", "auth_ar_",
            "confirmation_required", "request_not_yours", "redirect_to", "notes-web.agent-request", "unverified",
        })
        {
            Assert.Contains(name, section, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_fastapi_guide_has_the_agent_callers_section_before_the_check()   // criterion 33
    {
        var guide = Read("docs/integration/python-fastapi.md");
        var section = Section(guide, "## Agent callers (spec 0023)");

        foreach (var name in new[] { "current_agent", "allow_agents=True", "protected_resource_metadata", "bearer_challenge", "python-v0.3.0", "grant_id" })
        {
            Assert.Contains(name, section, StringComparison.Ordinal);
        }

        Assert.True(
            guide.IndexOf("\n## Agent callers (spec 0023)\n", StringComparison.Ordinal) < guide.IndexOf("\n## Check that it works\n", StringComparison.Ordinal),
            "the agent section comes before the check");
    }

    [Fact]
    public void The_threat_model_has_the_agents_section_and_the_residual_risks()   // spec 0023 → Threat-model additions
    {
        var model = Read("docs/security/threat-model.md");
        var section = Section(model, "## Agents and MCP servers (spec 0023)");

        Assert.All(Threats, threat => Assert.Contains($"| {threat} |", section, StringComparison.Ordinal));
        Assert.Contains("The audit log: 43 kinds", model, StringComparison.Ordinal);
        Assert.DoesNotContain("37 kinds", model, StringComparison.Ordinal);
        Assert.Contains("/auth/oauth/token", Section(model, "## The elements and their boundaries"), StringComparison.Ordinal);
        var cli = Section(model, "## Operator CLI");
        Assert.All(Commands, command => Assert.Contains(command, cli, StringComparison.Ordinal));
        var residual = Section(model, "## Residual risks");
        Assert.Contains("89 to 95 and 106 are spec 0023's", residual, StringComparison.Ordinal);
        Assert.Contains("\n106. **The token pruner holds grants for one transaction.**", residual, StringComparison.Ordinal);
        Assert.Contains("\n95. **Local agents cannot be blocked for good.**", residual, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_docs_reads_the_three_new_documents()   // criterion 33
    {
        var script = Read("scripts/check-docs.py");

        Assert.All(NewDocuments, path => Assert.Contains($"    \"{path}\",\n", script, StringComparison.Ordinal));
    }
}
