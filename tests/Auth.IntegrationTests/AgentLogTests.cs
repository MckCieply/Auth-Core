using Auth.IntegrationTests.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 25: no log line at the shipped levels holds a handle, ticket, code, token or binding value.</summary>
public sealed class AgentLogTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task No_log_line_at_the_shipped_levels_holds_a_secret()
    {
        var secrets = await RunEverySecretPathAsync();

        // The capture works: the registration's Information line is the record of an anonymous registration (Decision 18).
        Assert.Contains(Logs.Entries, e => e.Level == LogLevel.Information && e.Message.Contains(secrets.ClientId, StringComparison.Ordinal));
        // This host reads appsettings.json as shipped (OrgKeyRevokeTests does the same): no request line below Warning.
        Assert.DoesNotContain(Logs.Entries, e => e.Category.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) && e.Level < LogLevel.Warning);
        foreach (var secret in secrets.InUrls.Concat(secrets.Never))
        {
            Assert.False(Logs.Text.Contains(secret, StringComparison.Ordinal), "A log line at the shipped levels holds a secret.");
        }
    }
}
