using System.Globalization;
using Auth.Infrastructure;
using Auth.Infrastructure.Persistence;
using Auth.Server.Agents;
using Auth.Server.ApiKeys;
using Auth.Server.Tenancy;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Auth.Server.Admin;

/// <summary>
/// <c>auth-server admin ...</c>: the operator's commands (spec 0005 → Operator CLI), run by the same binary and image as the
/// service and working directly on its database with its configuration. It builds the host's services and never runs the
/// host: no listener, no background service, no key material. It does not migrate: a database the service has not
/// migrated is refused. Output is plain text, a refusal is <c>error: &lt;code&gt;</c> on the error stream and a non-zero
/// exit code, and nothing it prints or logs carries a connection string, a password or a token.
/// </summary>
public static class AdminCli
{
    public const int Done = 0;

    /// <summary>The command was understood and refused, with the error code it printed.</summary>
    public const int Refused = 1;

    /// <summary>The arguments were not understood.</summary>
    public const int UsageError = 2;

    /// <summary>The command could not be carried out: no database, a database that is not migrated, a broken setting.</summary>
    public const int Failed = 3;

    /// <param name="args">What follows <c>admin</c> on the command line.</param>
    /// <param name="configure">Lets a test add configuration; the command line itself never reaches the configuration.</param>
    public static async Task<int> RunAsync(
        string[] args, TextWriter output, TextWriter error, Action<WebApplicationBuilder>? configure = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        var parsed = AdminArguments.Parse(args);
        if (parsed.Command is not { } command)
        {
            await error.WriteLineAsync($"error: {parsed.Error}");
            await error.WriteLineAsync(AdminArguments.Usage);
            return UsageError;
        }

        try
        {
            // An empty argument list: the operator's own words (--force, --name) are not configuration.
            var builder = WebApplication.CreateBuilder([]);
            // No console logger: it writes to the process's own error stream, and EF Core logs a failed connection there with
            // the server, the database and a stack trace. This provider decides for itself, whatever the configured rules say.
            builder.Logging.ClearProviders();
            builder.Logging.AddProvider(new OperatorLogProvider(error));
            // Before the registrations below, which read the configuration as they are made.
            configure?.Invoke(builder);
            builder.Services.AddAuthPersistence(builder.Configuration);
            builder.Services.TryAddSingleton(TimeProvider.System);
            builder.Services.AddOpenIddict().AddCore(options => options.UseEntityFrameworkCore().UseDbContext<AuthDbContext>());
            builder.Services.AddTenancy(builder.Configuration, builder.Environment.ContentRootPath);

            await using var app = builder.Build();
            await app.Services.GetRequiredService<ManifestActivator>().ActivateAsync(cancellationToken);

            using var scope = app.Services.CreateScope();
            var operatorCommands = scope.ServiceProvider.GetRequiredService<OperatorCommands>();
            var keyCommands = scope.ServiceProvider.GetRequiredService<ApiKeyCommands>();
            var clientCommands = scope.ServiceProvider.GetRequiredService<AgentClientCommands>();
            return command switch
            {
                CreateKeyCommand or RevokeKeyCommand or ListKeysCommand => await ExecuteKeyAsync(command, keyCommands, output, error, cancellationToken),
                AddClientCommand or ListClientsCommand or BlockClientCommand or UnblockClientCommand =>
                    await ExecuteClientAsync(command, clientCommands, output, error, cancellationToken),
                _ => await ExecuteAsync(command, operatorCommands, output, error, cancellationToken),
            };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The type name only: the text of a database failure can quote the connection string. The one message that is
            // safe, and what the operator needs when a setting is missing, is our own: it names the key and never a value.
            var detail = exception is InvalidOperationException && exception.Message.StartsWith("Configuration value '", StringComparison.Ordinal)
                ? $": {exception.Message}"
                : "";
            await error.WriteLineAsync($"error: failed ({exception.GetType().Name}){detail}");
            return Failed;
        }
    }

    private static async Task<int> ExecuteAsync(
        AdminCommand command, OperatorCommands operatorCommands, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        switch (command)
        {
            case CreateOrgCommand create:
                var created = await operatorCommands.CreateOrgAsync(create.Name, cancellationToken);
                if (!created.Succeeded)
                {
                    return await RefusedAsync(created.Without, error);
                }

                await output.WriteLineAsync(created.Value.ToString("D", CultureInfo.InvariantCulture));
                return Done;

            case ListOrgsCommand:
                foreach (var org in await operatorCommands.ListOrgsAsync(cancellationToken))
                {
                    await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"{org.Id:D}\t{org.Name}\t{org.Members}"));
                }

                return Done;

            case InviteCommand invite:
                var invited = await operatorCommands.InviteAsync(invite.Org, invite.Email, invite.Role, cancellationToken);
                if (!invited.Succeeded)
                {
                    return await RefusedAsync(invited, error);
                }

                await output.WriteLineAsync("Invitation queued. The server mails it at its next poll, within a minute, and only while it is running.");
                return Done;

            case RemoveMemberCommand remove:
                var removed = await operatorCommands.RemoveMemberAsync(remove.Org, remove.Email, remove.Force, cancellationToken);
                if (!removed.Succeeded)
                {
                    return await RefusedAsync(removed.Without, error);
                }

                await output.WriteLineAsync(removed.Value!.AccountDeleted
                    ? "Member removed; the account is deleted."
                    : "Member removed; the account is kept.");
                return Done;

            case DeleteOrgCommand delete:
                var deleted = await operatorCommands.DeleteOrgAsync(delete.Org, delete.Confirm, cancellationToken);
                if (!deleted.Succeeded)
                {
                    return await RefusedAsync(deleted, error);
                }

                await output.WriteLineAsync("Company deleted; members with no other space lose their accounts too.");
                return Done;

            default:
                throw new InvalidOperationException("A command that the parser makes is not handled.");
        }
    }

    /// <summary>Spec 0020 → Operator CLI. The key is written to the output once, by <c>create-key</c>; nothing else prints or logs it.</summary>
    private static async Task<int> ExecuteKeyAsync(
        AdminCommand command, ApiKeyCommands keyCommands, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        switch (command)
        {
            case CreateKeyCommand create:
                var created = await keyCommands.CreateAsync(create.Org, create.Label, create.Permissions, create.Days, cancellationToken);
                if (!created.Succeeded)
                {
                    return await RefusedAsync(created.Without, error);
                }

                await output.WriteLineAsync("id " + created.Value!.Id);
                await output.WriteLineAsync("key " + created.Value.Key);
                await output.WriteLineAsync("expires " + ApiKeyFormat.Timestamp(created.Value.ExpiresAt));
                return Done;

            case RevokeKeyCommand revoke:
                // A whole key where the id belongs: a fixed hint, never the value, and nothing is looked up or audited.
                if (ApiKeyFormat.TryParse(revoke.Key, out _))
                {
                    await error.WriteLineAsync($"error: {TenancyErrors.NotFound}");
                    await error.WriteLineAsync("hint: that is a whole key, not its id: pass the 16 characters after authcore_");
                    return Refused;
                }

                var revoked = await keyCommands.RevokeAsync(revoke.Key, cancellationToken);
                if (!revoked.Succeeded)
                {
                    return await RefusedAsync(revoked.Without, error);
                }

                await output.WriteLineAsync((revoked.Value!.AlreadyRevoked ? "already revoked " : "revoked ") + revoked.Value.Id);
                return Done;

            case ListKeysCommand list:
                var listed = await keyCommands.ListAsync(list.Org, cancellationToken);
                if (!listed.Succeeded)
                {
                    return await RefusedAsync(listed.Without, error);
                }

                foreach (var key in listed.Value!)
                {
                    await output.WriteLineAsync(
                        $"{key.Id}\t{key.Label}\t{string.Join(',', key.Permissions)}\t{ApiKeyFormat.Timestamp(key.ExpiresAt)}\t{key.State}");
                }

                return Done;

            default:
                throw new InvalidOperationException("A command that the parser makes is not handled.");
        }
    }

    /// <summary>Spec 0023, Operator commands.</summary>
    private static async Task<int> ExecuteClientAsync(
        AdminCommand command, AgentClientCommands clientCommands, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        switch (command)
        {
            case AddClientCommand add:
                var added = await clientCommands.AddAsync(add.Name, add.RedirectUris, cancellationToken);
                if (!added.Succeeded)
                {
                    return await RefusedAsync(added.Without, error);
                }

                await output.WriteLineAsync(added.Value);
                return Done;

            case ListClientsCommand list:
                foreach (var line in await clientCommands.ListAsync(list.Blocked, cancellationToken))
                {
                    await output.WriteLineAsync(string.Join('	',
                        line.ClientId, line.Method, line.Name, line.VerifiedHost ?? "-", line.RedirectHosts, ApiKeyFormat.Timestamp(line.RegisteredAt),
                        line.LastUsedAt is { } used ? ApiKeyFormat.Timestamp(used) : "-",
                        line.ActiveGrants.ToString(CultureInfo.InvariantCulture),
                        line.BlockedAt is { } at ? ApiKeyFormat.Timestamp(at) : line.BlockedHost is { } host ? "host " + host : "-"));
                }

                return Done;

            case BlockClientCommand block:
                var blocked = await clientCommands.BlockAsync(block.Client, block.Host, cancellationToken);
                if (blocked.Error == AgentErrors.LoopbackHost)
                {
                    await error.WriteLineAsync($"error: {AgentErrors.LoopbackHost}");
                    await error.WriteLineAsync("hint: loopback hosts cannot be blocked; block the client id instead");
                    return Refused;
                }

                if (blocked.Error == AgentErrors.SingleLabelHost)
                {
                    await error.WriteLineAsync($"error: {AgentErrors.SingleLabelHost}");
                    await error.WriteLineAsync("hint: a host with one label would cover every name under it; block the site's own name, such as example.com");
                    return Refused;
                }

                if (!blocked.Succeeded)
                {
                    return await RefusedAsync(blocked.Without, error);
                }

                await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"blocked, {blocked.Value} grants revoked"));
                return Done;

            case UnblockClientCommand unblock:
                var unblocked = await clientCommands.UnblockAsync(unblock.Client, unblock.Host, cancellationToken);
                if (!unblocked.Succeeded)
                {
                    return await RefusedAsync(unblocked.Without, error);
                }

                if (unblocked.Value.Covering is { } covering)
                {
                    await output.WriteLineAsync(unblocked.Value.Removed ? $"unblocked; still covered by {covering}" : $"nothing removed: still covered by {covering}");
                    return Done;
                }

                await output.WriteLineAsync("unblocked");
                return Done;

            default:
                throw new InvalidOperationException("A command that the parser makes is not handled.");
        }
    }

    private static async Task<int> RefusedAsync(Outcome outcome, TextWriter error)
    {
        var wait = outcome.Error == TenancyErrors.TooManyAttempts
            ? string.Create(CultureInfo.InvariantCulture, $" (retry in {Math.Max(1, (long)Math.Ceiling(outcome.RetryAfter.TotalSeconds))} seconds)")
            : "";
        await error.WriteLineAsync($"error: {outcome.Error}{wait}");
        return Refused;
    }

    /// <summary>
    /// The service's own warnings and errors (a manifest that was not used, with the reason) as one line each on the error
    /// stream, <c>log: Error Category: message</c>. Nothing else: not another library's categories, and never an exception,
    /// whose text can quote the connection string and whose stack trace is not for the operator.
    /// </summary>
    private sealed class OperatorLogProvider(TextWriter error) : ILoggerProvider
    {
        private readonly object _gate = new();

        public ILogger CreateLogger(string categoryName) => new OperatorLogger(categoryName, error, _gate);

        public void Dispose()
        {
        }
    }

    private sealed class OperatorLogger(string category, TextWriter error, object gate) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) =>
            logLevel is >= LogLevel.Warning and not LogLevel.None && category.StartsWith("Auth.", StringComparison.Ordinal);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var message = formatter(state, null).ReplaceLineEndings(" ");
            lock (gate)
            {
                error.WriteLine($"log: {logLevel} {category}: {message}");
            }
        }
    }
}
