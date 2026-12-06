using System.Net;
using Auth.Server.Tokens;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Auth.Server.Seeding;

/// <summary>
/// The development seed's switch and its guards (spec 0022, C2). Read first in Program.cs, before the key files, the database and the
/// issuer, so a host with a seed value outside Development stops with the seed's message and nothing else. Messages name keys, never values.
/// </summary>
public sealed class DevSeedSettings
{
    public const string SectionName = "Auth:DevSeed";
    public const string EnabledKey = SectionName + ":Enabled";
    public const string MemberEmailKey = SectionName + ":MemberEmail";
    public const string MemberPasswordKey = SectionName + ":MemberPassword";

    /// <summary>The seed's keys in the order of the spec's table: G2 names the first one that is set.</summary>
    public static IReadOnlyList<string> Keys { get; } =
        ["Enabled", "Email", "Password", "MemberEmail", "MemberPassword", "UnverifiedEmail", "UnverifiedPassword", "OrgName", "SecondOrgName"];

    private DevSeedSettings(bool enabled, bool warnMissingOptIn)
    {
        Enabled = enabled;
        WarnMissingOptIn = warnMissingOptIn;
    }

    /// <summary>G1: the seed runs only in Development with <c>Auth:DevSeed:Enabled=true</c>.</summary>
    public bool Enabled { get; }

    /// <summary>Development, <c>Email</c> set and <c>Enabled</c> absent: the seeder logs one warning naming the opt-in.</summary>
    public bool WarnMissingOptIn { get; }

    public static DevSeedSettings Load(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        var section = configuration.GetSection(SectionName);

        if (!environment.IsDevelopment())
        {
            // G2: any non-blank seed value outside Development stops the start.
            var key = FirstSetKey(section);
            if (key is not null)
            {
                throw new InvalidOperationException($"Configuration value '{SectionName}:{key}' is for the Development environment only: remove it.");
            }

            return new DevSeedSettings(enabled: false, warnMissingOptIn: false);
        }

        // G3: true or false, in any case; anything else stops the start. The value is never part of the message.
        var raw = section["Enabled"];
        bool enabled;
        if (string.IsNullOrWhiteSpace(raw) || string.Equals(raw.Trim(), "false", StringComparison.OrdinalIgnoreCase))
        {
            enabled = false;
        }
        else if (string.Equals(raw.Trim(), "true", StringComparison.OrdinalIgnoreCase))
        {
            enabled = true;
        }
        else
        {
            throw new InvalidOperationException($"Configuration value '{EnabledKey}' must be 'true' or 'false'.");
        }

        // G4: with the seed on, the effective issuer must be local.
        if (enabled && !IssuerIsLocal(configuration[TokenOptions.IssuerKey]))
        {
            throw new InvalidOperationException(
                "The development seed runs only with a local issuer: 'Auth:DevSeed:Enabled' is true and 'Auth:Tokens:Issuer' is not local.");
        }

        var warn = string.IsNullOrWhiteSpace(raw) && !string.IsNullOrWhiteSpace(section["Email"]);
        return new DevSeedSettings(enabled, warn);
    }

    /// <summary>
    /// The effective issuer (the configured one, else <see cref="TokenOptions"/>' default) has the host <c>localhost</c>, a
    /// <c>*.localhost</c> name or a loopback address. A value that is not an absolute URI counts as local here: AddAuthOpenIddict
    /// refuses it with its own message.
    /// </summary>
    internal static bool IssuerIsLocal(string? configuredIssuer)
    {
        var value = string.IsNullOrWhiteSpace(configuredIssuer) ? new TokenOptions().Issuer : configuredIssuer;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            return true;
        }

        if (string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IPAddress.TryParse(uri.DnsSafeHost, out var address) && IPAddress.IsLoopback(address);
    }

    /// <summary>The first key of <see cref="Keys"/> with a non-blank value at any depth below it; else any other key, by ordinal name.</summary>
    private static string? FirstSetKey(IConfigurationSection section)
    {
        var set = section.AsEnumerable(makePathsRelative: true)
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Value))
            .Select(pair => pair.Key.Split(ConfigurationPath.KeyDelimiter)[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (set.Count == 0)
        {
            return null;
        }

        return Keys.FirstOrDefault(key => set.Contains(key, StringComparer.OrdinalIgnoreCase))
            ?? set.Order(StringComparer.Ordinal).First();
    }
}
