namespace Auth.Server.Admin;

/// <summary>A command of <c>auth-server admin</c>, parsed.</summary>
public abstract record AdminCommand;

public sealed record CreateOrgCommand(string Name) : AdminCommand;

public sealed record InviteCommand(string Org, string Email, string Role) : AdminCommand;

public sealed record ListOrgsCommand : AdminCommand;

public sealed record RemoveMemberCommand(string Org, string Email, bool Force) : AdminCommand;

public sealed record DeleteOrgCommand(string Org, string Confirm) : AdminCommand;

public sealed record CreateKeyCommand(string Org, string Label, string Permissions, string Days) : AdminCommand;

public sealed record RevokeKeyCommand(string Key) : AdminCommand;

public sealed record ListKeysCommand(string Org) : AdminCommand;

public sealed record AddClientCommand(string Name, IReadOnlyList<string> RedirectUris) : AdminCommand;

public sealed record ListClientsCommand(bool Blocked) : AdminCommand;

public sealed record BlockClientCommand(string? Client, string? Host) : AdminCommand;

public sealed record UnblockClientCommand(string? Client, string? Host) : AdminCommand;

/// <summary>The outcome of reading the arguments: a command, or the code of what is wrong with them.</summary>
public readonly record struct AdminParseResult(AdminCommand? Command, string? Error);

/// <summary>
/// Reads the arguments of the twelve operator commands by hand (spec 0005 → Operator CLI, spec 0008): <c>--name value</c> or
/// <c>--name=value</c> in any order, and the flag <c>--force</c> on <c>remove-member</c>. Twelve commands do not need a
/// command-line library, and a library is one more dependency in an image that has to stay small.
/// </summary>
public static class AdminArguments
{
    public const string Usage =
        """
        usage: auth-server admin <command>
          create-org    --name <name>
          invite        --org <id> --email <email> --role <name>
          list-orgs
          remove-member --org <id> --email <email> [--force]
          delete-org    --org <id> --confirm <name>
          create-key    --org <id> --label <text> --permissions <a,b,...> --days <n>
          revoke-key    --key <id>
          list-keys     --org <id>
          add-client     --name <name> --redirect-uri <uri> [--redirect-uri <uri> ...]
          list-clients   [--blocked]
          block-client   --client <id> | --host <host>
          unblock-client --client <id> | --host <host>
        """;

    // Options: required once. Flags: present or not. Repeatable: required at least once, any number of times. OneOf: exactly one of them.
    private static readonly Dictionary<string, (string[] Options, string[] Flags, string[] Repeatable, string[] OneOf)> Commands = new(StringComparer.Ordinal)
    {
        ["create-org"] = (["name"], [], [], []),
        ["invite"] = (["org", "email", "role"], [], [], []),
        ["list-orgs"] = ([], [], [], []),
        ["remove-member"] = (["org", "email"], ["force"], [], []),
        ["delete-org"] = (["org", "confirm"], [], [], []),
        ["create-key"] = (["org", "label", "permissions", "days"], [], [], []),
        ["revoke-key"] = (["key"], [], [], []),
        ["list-keys"] = (["org"], [], [], []),
        ["add-client"] = (["name"], [], ["redirect-uri"], []),
        ["list-clients"] = ([], ["blocked"], [], []),
        ["block-client"] = ([], [], [], ["client", "host"]),
        ["unblock-client"] = ([], [], [], ["client", "host"]),
    };

    /// <param name="args">What follows <c>admin</c> on the command line.</param>
    public static AdminParseResult Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (args.Count == 0)
        {
            return Fail("missing_command");
        }

        if (!Commands.TryGetValue(args[0], out var spec))
        {
            return Fail("unknown_command");
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var flags = new HashSet<string>(StringComparer.Ordinal);
        var repeated = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        for (var i = 1; i < args.Count; i++)
        {
            var argument = args[i];
            if (!argument.StartsWith("--", StringComparison.Ordinal))
            {
                return Fail("unexpected_argument");
            }

            var (name, inline) = Split(argument[2..]);
            if (spec.Flags.Contains(name, StringComparer.Ordinal) && inline is null)
            {
                if (!flags.Add(name))
                {
                    return Fail("duplicate_option");
                }

                continue;
            }

            var isRepeatable = spec.Repeatable.Contains(name, StringComparer.Ordinal);
            if (!isRepeatable && !spec.Options.Contains(name, StringComparer.Ordinal) && !spec.OneOf.Contains(name, StringComparer.Ordinal))
            {
                return Fail("unknown_option");
            }

            string value;
            if (inline is not null)
            {
                value = inline;
            }
            else if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                value = args[++i];
            }
            else
            {
                return Fail("missing_value");
            }

            if (isRepeatable)
            {
                if (!repeated.TryAdd(name, [value]))
                {
                    repeated[name].Add(value);
                }
            }
            else if (!values.TryAdd(name, value))
            {
                return Fail("duplicate_option");
            }
        }

        if (spec.Options.Any(option => !values.ContainsKey(option)) || spec.Repeatable.Any(option => !repeated.ContainsKey(option)))
        {
            return Fail("missing_option");
        }

        if (spec.OneOf.Length > 0)
        {
            var present = spec.OneOf.Count(values.ContainsKey);
            if (present == 0)
            {
                return Fail("missing_option");
            }

            if (present > 1)
            {
                return Fail("unexpected_argument");
            }
        }

        return new AdminParseResult(
            args[0] switch
            {
                "create-org" => new CreateOrgCommand(values["name"]),
                "invite" => new InviteCommand(values["org"], values["email"], values["role"]),
                "list-orgs" => new ListOrgsCommand(),
                "delete-org" => new DeleteOrgCommand(values["org"], values["confirm"]),
                "create-key" => new CreateKeyCommand(values["org"], values["label"], values["permissions"], values["days"]),
                "revoke-key" => new RevokeKeyCommand(values["key"]),
                "list-keys" => new ListKeysCommand(values["org"]),
                "add-client" => new AddClientCommand(values["name"], repeated["redirect-uri"]),
                "list-clients" => new ListClientsCommand(flags.Contains("blocked")),
                "block-client" => new BlockClientCommand(values.GetValueOrDefault("client"), values.GetValueOrDefault("host")),
                "unblock-client" => new UnblockClientCommand(values.GetValueOrDefault("client"), values.GetValueOrDefault("host")),
                _ => new RemoveMemberCommand(values["org"], values["email"], flags.Contains("force")),
            },
            null);
    }

    private static (string Name, string? Value) Split(string option)
    {
        var equals = option.IndexOf('=', StringComparison.Ordinal);
        return equals < 0 ? (option, null) : (option[..equals], option[(equals + 1)..]);
    }

    private static AdminParseResult Fail(string error) => new(null, error);
}
