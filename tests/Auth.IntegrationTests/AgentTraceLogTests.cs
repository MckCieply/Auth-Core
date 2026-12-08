using Auth.IntegrationTests.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0023, criterion 25 at every level: a code, a token or a binding value is in no line at all. The handle and the ticket travel in
/// URLs, so only the request lines of ASP.NET Core and OpenIddict's dispatchers below Warning may hold them, the levels appsettings.json
/// turns off (residual risk 94, as Decision 17 of spec 0021 for a key in a path).
/// </summary>
public sealed class AgentTraceLogTests : AgentTestBase
{
    private static readonly string[] UrlLoggers =
        ["Microsoft.AspNetCore", "OpenIddict.Server.OpenIddictServerDispatcher", "OpenIddict.Client.OpenIddictClientDispatcher"];

    public AgentTraceLogTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        foreach (var category in new[]
        {
            "Default", "Microsoft", "Microsoft.AspNetCore", "Microsoft.EntityFrameworkCore", "OpenIddict",
            "OpenIddict.Server.OpenIddictServerDispatcher", "OpenIddict.Client.OpenIddictClientDispatcher",
            "OpenIddict.Validation.OpenIddictValidationDispatcher",
        })
        {
            Factory.WithSetting("Logging:LogLevel:" + category, "Trace");
        }
    }

    [Fact]
    public async Task No_log_line_at_trace_holds_a_code_a_token_or_a_binding_and_urls_stay_in_request_lines()
    {
        var secrets = await RunEverySecretPathAsync();

        Assert.Contains(Logs.Entries, e => e.Level <= LogLevel.Debug);   // the capture reached below Information
        Assert.Contains(Logs.Entries, e => e.Category.StartsWith("OpenIddict.", StringComparison.Ordinal));
        Assert.Contains(Logs.Entries, e => e.Level == LogLevel.Debug && e.Category.StartsWith("OpenIddict", StringComparison.Ordinal));   // the cap stops Trace only
        Assert.DoesNotContain(Logs.Entries, e => e.Level == LogLevel.Trace && e.Category.StartsWith("OpenIddict", StringComparison.Ordinal));   // the cap wins over the configured Trace
        foreach (var secret in secrets.Never)
        {
            Assert.False(Logs.Text.Contains(secret, StringComparison.Ordinal), "A log line holds a code, a token or a binding value.");
        }

        var holding = Logs.Entries.Where(e => secrets.InUrls.Any(s => e.Message.Contains(s, StringComparison.Ordinal))).ToList();
        Assert.All(holding, e =>
        {
            Assert.True(e.Level < LogLevel.Warning, $"{e.Category} logs a handle or a ticket at {e.Level}.");
            Assert.Contains(UrlLoggers, l => e.Category.StartsWith(l, StringComparison.Ordinal));
        });
    }
}
