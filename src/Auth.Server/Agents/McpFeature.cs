using Auth.Server.Tenancy;
using Auth.Server.Tokens;
using Microsoft.Extensions.Options;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → The switch: the feature exists only while the manifest's <c>mcp.enabled</c> is true and the configuration is complete.
/// Read once, at the first use after the manifest is activated (<c>Program.cs</c> calls <see cref="Start"/>), and never again.
/// </summary>
public sealed partial class McpFeature(
    ManifestHolder holder, IConfiguration configuration, IHostEnvironment environment, IOptions<TokenOptions> tokens, ILogger<McpFeature> logger)
{
    private readonly Lock _gate = new();
    private volatile bool _started;
    private McpOption _option = McpOption.Off;
    private McpSettings _settings = McpSettings.NotRead;

    public bool Requested
    {
        get
        {
            Start();
            return _option.Enabled;
        }
    }

    public bool Enabled => Requested && _settings.Complete;

    public McpOption Option
    {
        get
        {
            Start();
            return _option;
        }
    }

    public McpSettings Settings
    {
        get
        {
            Start();
            return _settings;
        }
    }

    public string Issuer => tokens.Value.Issuer;

    /// <summary>The consent screen; read it only while <see cref="Enabled"/>.</summary>
    public Uri ConsentUrl => Settings.ConsentUrl ?? throw new InvalidOperationException("MCP authorization is off.");

    public void Start()
    {
        if (_started)
        {
            return;
        }

        lock (_gate)
        {
            if (_started)
            {
                return;
            }

            var option = holder.Current.Mcp;
            if (option.Enabled)
            {
                var settings = McpSettings.Load(configuration, environment.IsDevelopment(), tokens.Value.Issuer, tokens.Value.Audience);
                if (!settings.Complete)
                {
                    LogIncomplete(logger, settings.ProblemKey!, settings.ProblemRule!);
                }
                else
                {
                    LogOn(logger, settings.Resources.Count);
                }

                _settings = settings;
            }

            _option = option;
            _started = true;   // last: a reader that sees it set sees the values too
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "MCP authorization is on in the manifest, but {Key} {Rule}: the feature is off until the configuration is fixed and Auth-Core restarts.")]
    private static partial void LogIncomplete(ILogger logger, string key, string rule);

    [LoggerMessage(Level = LogLevel.Information, Message = "MCP authorization is on for {Count} resource(s).")]
    private static partial void LogOn(ILogger logger, int count);
}
