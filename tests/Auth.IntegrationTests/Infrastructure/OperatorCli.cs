using System.Globalization;
using Auth.Server.Admin;
using Auth.Server.Tenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>Runs the operator's command the way the container does: the same code, the database and manifest of a test host.</summary>
public static class OperatorCli
{
    public sealed record Result(int Exit, string Out, string Error);

    public static Task<Result> RunAsync(AuthAppFactory factory, params string[] args) => RunWithAsync(factory, _ => { }, args);

    /// <summary>
    /// As <see cref="RunAsync"/>, with <paramref name="extra"/> run on the command's builder after the host's settings: a test adds a log
    /// provider or a level there (spec 0020, criterion 21).
    /// </summary>
    public static async Task<Result> RunWithAsync(AuthAppFactory factory, Action<WebApplicationBuilder> extra, params string[] args)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(extra);

        _ = factory.Services;   // starts the host, which migrates and seeds the database
        var output = new StringWriter(CultureInfo.InvariantCulture);
        var error = new StringWriter(CultureInfo.InvariantCulture);
        var exit = await AdminCli.RunAsync(
            args,
            output,
            error,
            builder =>
            {
                builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Auth"] = factory.ConnectionString,
                    [ManifestSettings.PathKey] = factory.ManifestPath,
                });
                extra(builder);
            },
            TestContext.Current.CancellationToken);
        return new Result(exit, output.ToString(), error.ToString());
    }
}
