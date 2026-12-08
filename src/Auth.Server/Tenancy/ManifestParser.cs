using System.Globalization;
using System.Text;
using Auth.Server.Providers;
using Auth.Server.Requests;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using YamlScalar = YamlDotNet.Core.Events.Scalar;

namespace Auth.Server.Tenancy;

/// <summary>The outcome of reading a manifest: the manifest, or the reason the text is not one.</summary>
public readonly record struct ManifestParseResult(Manifest? Manifest, string? Error);

/// <summary>
/// Reads and validates the product's <c>auth.yaml</c> as a whole (spec 0005 → Manifest). It never throws for bad
/// input: a broken file must not stop the service, so the caller gets the reason instead.
/// </summary>
public static class ManifestParser
{
    /// <summary>The largest manifest read, in bytes. A permission list does not come close.</summary>
    public const int MaxBytes = 64 * 1024;

    private const int MaxPermissions = 500;
    private const int MaxDefaultRoles = 100;

    // Spelled out, so that the escape written into a reason is not read as an escape of this file.
    private const char Backslash = (char)0x5C;

    private static readonly IDeserializer Yaml = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .WithDuplicateKeyChecking()
        .Build();

    public static ManifestParseResult Parse(string yaml)
    {
        ArgumentNullException.ThrowIfNull(yaml);

        try
        {
            if (StructureError(yaml) is { } structure)
            {
                return Fail(structure);
            }

            if (ApiKeysShapeError(yaml) is { } apiKeys)
            {
                return Fail(apiKeys);
            }

            if (McpShapeError(yaml) is { } mcp)
            {
                return Fail(mcp);
            }

            var document = Yaml.Deserialize<ManifestDocument?>(yaml);
            return document is null ? Fail("the file is empty") : Validate(document);
        }
        catch (Exception exception) when (exception is YamlException or InvalidOperationException or ArgumentException or FormatException)
        {
            // YamlDotNet's scanner reports some malformed input (an unterminated flow sequence) as an
            // InvalidOperationException, not as a YamlException. Either way the file is not a manifest.
            return Fail("the file is not valid YAML for a manifest: " + exception.Message);
        }
    }

    /// <summary>Anchors, aliases and a second document have no use here, and aliases are how a small file becomes a huge one.</summary>
    private static string? StructureError(string yaml)
    {
        var parser = new Parser(new StringReader(yaml));
        var documents = 0;
        while (parser.MoveNext())
        {
            switch (parser.Current)
            {
                case DocumentStart:
                    documents++;
                    break;
                case AnchorAlias:
                    return "aliases are not allowed";
                case NodeEvent { Anchor.IsEmpty: false }:
                    return "anchors are not allowed";
            }
        }

        return documents > 1 ? "the file holds more than one document" : null;
    }

    /// <summary>
    /// Spec 0020 → Manifest: the block <c>api_keys</c> is checked on the events, because the deserializer would turn <c>'true'</c>
    /// or <c>!!bool true</c> into the same text as a plain <c>true</c>. <c>enabled</c> is a plain, untagged <c>true</c> or
    /// <c>false</c>; <c>max_lifetime_days</c> a plain whole number from 1 to 365 without a sign or a leading zero; no other key.
    /// Any other shape of the whole file is left to the deserializer.
    /// </summary>
    private static string? ApiKeysShapeError(string yaml)
    {
        var parser = new Parser(new StringReader(yaml));
        if (!parser.TryConsume<StreamStart>(out _) || !parser.TryConsume<DocumentStart>(out _) || !parser.TryConsume<MappingStart>(out _))
        {
            return null;
        }

        while (!parser.Accept<MappingEnd>(out _))
        {
            if (!parser.TryConsume<YamlScalar>(out var key))
            {
                return null;   // a key that is not text: the deserializer refuses the file
            }

            if (key.Value == "api_keys")
            {
                return ApiKeysBlockError(parser);
            }

            parser.SkipThisAndNestedEvents();
        }

        return null;
    }

    /// <summary>
    /// Spec 0023 → The manifest block: <c>mcp</c> is checked on the events like <c>api_keys</c>. Each value is a plain, untagged
    /// <c>true</c> or <c>false</c>; no other key; <c>dynamic_registration</c> (default true) needs <c>self_registration</c> (default true).
    /// </summary>
    private static string? McpShapeError(string yaml)
    {
        var parser = new Parser(new StringReader(yaml));
        if (!parser.TryConsume<StreamStart>(out _) || !parser.TryConsume<DocumentStart>(out _) || !parser.TryConsume<MappingStart>(out _))
        {
            return null;
        }

        while (!parser.Accept<MappingEnd>(out _))
        {
            if (!parser.TryConsume<YamlScalar>(out var key))
            {
                return null;
            }

            if (key.Value == "mcp")
            {
                return McpBlockError(parser);
            }

            parser.SkipThisAndNestedEvents();
        }

        return null;
    }

    private static string? McpBlockError(IParser parser)
    {
        const string NotABlock = "mcp must be a block with the key 'enabled'";
        if (parser.TryConsume<YamlScalar>(out var empty))
        {
            return IsPlain(empty) && empty.Value is "" or "~" or "null" or "Null" or "NULL" ? null : NotABlock;
        }

        if (!parser.TryConsume<MappingStart>(out _))
        {
            return NotABlock;
        }

        string? enabled = null;
        var self = "true";
        var dynamic = "true";
        while (!parser.TryConsume<MappingEnd>(out _))
        {
            if (!parser.TryConsume<YamlScalar>(out var key))
            {
                return NotABlock;
            }

            if (key.Value is not ("enabled" or "self_registration" or "dynamic_registration"))
            {
                return $"mcp holds the unknown key '{key.Value}'";
            }

            if (!parser.TryConsume<YamlScalar>(out var value) || !IsPlain(value) || value.Value is not ("true" or "false"))
            {
                return $"mcp.{key.Value} must be true or false";
            }

            switch (key.Value)
            {
                case "enabled": enabled = value.Value; break;
                case "self_registration": self = value.Value; break;
                default: dynamic = value.Value; break;
            }
        }

        if (enabled is null)
        {
            return "mcp.enabled is missing";
        }

        return dynamic == "true" && self == "false" ? "mcp.dynamic_registration: true needs mcp.self_registration: true" : null;
    }

    private static string? ApiKeysBlockError(IParser parser)
    {
        const string NotABlock = "api_keys must be a block with the key 'enabled'";
        if (parser.TryConsume<YamlScalar>(out var empty))
        {
            // `api_keys:` and `api_keys: ~` hold no block, which is off.
            return IsPlain(empty) && empty.Value is "" or "~" or "null" or "Null" or "NULL" ? null : NotABlock;
        }

        if (!parser.TryConsume<MappingStart>(out _))
        {
            return NotABlock;
        }

        var hasEnabled = false;
        while (!parser.TryConsume<MappingEnd>(out _))
        {
            if (!parser.TryConsume<YamlScalar>(out var key))
            {
                return NotABlock;
            }

            switch (key.Value)
            {
                case "enabled":
                    if (!parser.TryConsume<YamlScalar>(out var enabled) || !IsPlain(enabled) || enabled.Value is not ("true" or "false"))
                    {
                        return "api_keys.enabled must be true or false";
                    }

                    hasEnabled = true;
                    break;
                case "max_lifetime_days":
                    if (!parser.TryConsume<YamlScalar>(out var days) || !IsPlain(days) || !IsLifetime(days.Value))
                    {
                        return $"api_keys.max_lifetime_days must be a whole number from 1 to {ApiKeysOption.LifetimeCeilingDays}";
                    }

                    break;
                default:
                    return $"api_keys holds the unknown key '{key.Value}'";
            }
        }

        return hasEnabled ? null : "api_keys.enabled is missing";
    }

    private static bool IsPlain(YamlScalar scalar) => scalar.Style == ScalarStyle.Plain && scalar.Tag.IsEmpty;

    private static bool IsLifetime(string text) =>
        text.Length is >= 1 and <= 3
        && text[0] is >= '1' and <= '9'
        && text.All(char.IsAsciiDigit)
        && int.Parse(text, CultureInfo.InvariantCulture) <= ApiKeysOption.LifetimeCeilingDays;

    private static ManifestParseResult Validate(ManifestDocument document)
    {
        var permissions = (document.Permissions ?? []).Select(p => p ?? "").ToList();
        if (permissions.Count > MaxPermissions)
        {
            return Fail($"more than {MaxPermissions} permissions");
        }

        if (permissions.FirstOrDefault(p => !PermissionCatalog.IsWellFormed(p)) is { } malformed)
        {
            return Fail($"permission '{malformed}' must be 1-64 lowercase letters, digits, '_', '-' or ':', starting with a letter");
        }

        permissions = [.. permissions.Distinct(StringComparer.Ordinal)];

        // Spec 0021: keys:manage is a built-in of API keys; listed while they are off, it would be a permission nobody can use.
        var keysOn = document.ApiKeys is { Enabled: "true" };
        if (!keysOn && permissions.Contains(PermissionCatalog.KeysManage, StringComparer.Ordinal))
        {
            return Fail("permission 'keys:manage' is reserved for API keys: list it only with api_keys.enabled: true");
        }

        var catalog = new PermissionCatalog(permissions, keysOn);

        var roles = document.DefaultRoles ?? [];
        if (roles.Count is 0 or > MaxDefaultRoles)
        {
            return Fail($"default_roles must hold between 1 and {MaxDefaultRoles} roles");
        }

        var defaults = new List<DefaultRole>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, listed) in roles)
        {
            if (!NameInput.IsValid(name))
            {
                return Fail($"default role name '{name}' is not a valid name");
            }

            if (!seen.Add(NameInput.Normalize(name)))
            {
                return Fail($"default role '{name}' is declared twice (names are compared without regard to case)");
            }

            var held = (listed ?? []).Select(p => p ?? "").ToList();
            if (held.FirstOrDefault(p => !catalog.Accepts(p)) is { } unknown)
            {
                return Fail($"default role '{name}' holds '{unknown}', which is not in the catalog");
            }

            // `*` already holds the rest: a role that lists it is `*` alone, wherever it is copied.
            defaults.Add(new DefaultRole(
                name,
                held.Contains(PermissionCatalog.All, StringComparer.Ordinal)
                    ? [PermissionCatalog.All]
                    : [.. held.Distinct(StringComparer.Ordinal)]));
        }

        if (!defaults.Any(r => catalog.Expand(r.Permissions).Contains(PermissionCatalog.MembersManage)))
        {
            return Fail($"at least one default role must hold '{PermissionCatalog.MembersManage}' or '*', so that the first admin of a company can manage it");
        }

        // A missing value (`signup:` or `signup: ~`) is the same as a missing key. Any other text must be one of the two names exactly.
        if (!SignupModes.TryParse(document.Signup ?? SignupModes.InviteOnlyName, out var signup))
        {
            return Fail($"signup must be '{SignupModes.InviteOnlyName}' or '{SignupModes.SelfServiceName}'");
        }

        // Spec 0016: the key `org_creation`. A missing value (`org_creation:` or `~`) is the same as a missing key; any other text, an empty
        // one included, must be one of the two names exactly (no trimming, no case folding).
        var orgCreationText = document.OrgCreation ?? OrgCreationModes.OffName;
        if (orgCreationText is not (OrgCreationModes.OffName or OrgCreationModes.SelfServiceName))
        {
            return Fail($"org_creation must be '{OrgCreationModes.OffName}' or '{OrgCreationModes.SelfServiceName}'");
        }

        var orgCreation = orgCreationText == OrgCreationModes.SelfServiceName;

        // Spec 0010: the block `private`. `private:` with no value is no block. Its switch is on with `self-service` only, and any other value
        // leaves it off (unlike the top-level `signup`, which refuses a value it does not know). The private role never manages a company.
        var privateSignup = string.Equals(document.Private?.Signup, SignupModes.SelfServiceName, StringComparison.Ordinal);
        var privateListed = (document.Private?.Permissions ?? []).Select(p => p ?? "").ToList();
        if (privateListed.Count > MaxPermissions)
        {
            return Fail($"private.permissions must hold at most {MaxPermissions} permissions");
        }

        if (privateListed.FirstOrDefault(p => p == PermissionCatalog.All || PermissionCatalog.IsBuiltIn(p)) is { } managing)
        {
            return Fail($"private.permissions may not hold '{managing}': a private account manages no company");
        }

        if (privateListed.FirstOrDefault(p => !catalog.Accepts(p)) is { } outside)
        {
            return Fail($"private.permissions holds '{outside}', which is not in the catalog");
        }

        List<string> privatePermissions = [.. privateListed.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

        // Specs 0011 and 0012: the key `providers`. `providers:` with no value is none; every name must be one of the three exactly; duplicates
        // fold and the first place is kept, because the order is the order of the buttons.
        var providersListed = (document.Providers ?? []).Select(p => p ?? "").ToList();
        if (providersListed.FirstOrDefault(p => !ProviderNames.IsName(p)) is { } refused)
        {
            return Fail($"providers holds '{refused}', which is not one of {string.Join(", ", ProviderNames.All.Select(name => "'" + name + "'"))}");
        }

        List<string> providers = [.. providersListed.Distinct(StringComparer.Ordinal)];

        // Spec 0020: the shape of the block was checked on the events (ApiKeysShapeError); only `true` turns keys on.
        var apiKeys = keysOn
            ? new ApiKeysOption(
                true,
                document.ApiKeys?.MaxLifetimeDays is { } days ? int.Parse(days, CultureInfo.InvariantCulture) : ApiKeysOption.DefaultMaxLifetimeDays)
            : null;
        // Spec 0023: the shape of the block was checked on the events (McpShapeError); only `true` turns it on.
        var mcp = document.Mcp is { Enabled: "true" } block
            ? new McpOption(true, block.SelfRegistration != "false", block.DynamicRegistration != "false")
            : null;
        return new ManifestParseResult(
            new Manifest(permissions, defaults, signup, privateSignup, privatePermissions, providers, orgCreation, apiKeys, mcp), null);
    }

    private static ManifestParseResult Fail(string error) => new(null, Printable(error));

    /// <summary>
    /// The reason as it may be logged. It can quote a name from the file, and a name refused because it holds a line break
    /// or an escape character must not forge a log line or drive a terminal: such characters (control and format
    /// characters, line and paragraph separators, lone surrogates) are written as <c>\uXXXX</c> text.
    /// </summary>
    private static string Printable(string text)
    {
        var printable = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsSurrogatePair(text, i))
            {
                printable.Append(c).Append(text[++i]);
            }
            else if (char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.Surrogate)
            {
                printable.Append(CultureInfo.InvariantCulture, $"{Backslash}u{(int)c:X4}");
            }
            else
            {
                printable.Append(c);
            }
        }

        return printable.ToString();
    }

    // Public properties because the deserializer sets them; unknown keys are an error, so a typo is not an empty list.
    internal sealed class ManifestDocument
    {
        public List<string?>? Permissions { get; set; }

        // `invite-only` or `self-service` (spec 0009); a text so that any other value reaches the check above instead of a binding error.
        public string? Signup { get; set; }

        // `off` or `self-service` (spec 0016); a text, so that any other value reaches the check above instead of a binding error.
        public string? OrgCreation { get; set; }

        // The block of spec 0010. Its own keys only: any other is an error, like a typo at the top level.
        public PrivateDocument? Private { get; set; }

        // Spec 0011: the providers a product offers. A list of texts, so that any other value reaches the check above.
        public List<string?>? Providers { get; set; }

        // Ordered: the roles keep the order of the file, which the development seeder reads.
        public OrderedDictionary<string, List<string?>?>? DefaultRoles { get; set; }

        // Spec 0020: the block `api_keys`, as texts; its shape is checked on the events first.
        public ApiKeysDocument? ApiKeys { get; set; }

        // The block `mcp` (spec 0023 → The manifest block); its shape is checked on the events first.
        public McpDocument? Mcp { get; set; }
    }

    // The block `private` (spec 0010 → Manifest). The switch is a text, so that any value reaches the rule above.
    internal sealed class PrivateDocument
    {
        public string? Signup { get; set; }

        public List<string?>? Permissions { get; set; }
    }

    // The block `api_keys` (spec 0020 → Manifest).
    internal sealed class ApiKeysDocument
    {
        public string? Enabled { get; set; }

        public string? MaxLifetimeDays { get; set; }
    }

    // The block `mcp` (spec 0023 → The manifest block).
    internal sealed class McpDocument
    {
        public string? Enabled { get; set; }

        public string? SelfRegistration { get; set; }

        public string? DynamicRegistration { get; set; }
    }
}
