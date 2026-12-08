using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.Extensions.Logging;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 25 (first arrival): no log line holds the handle or the binding value, even with ASP.NET Core at Trace.</summary>
public sealed class AuthorizeHandleLogTests : AgentTestBase
{
    public AuthorizeHandleLogTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        foreach (var category in new[] { "Default", "Microsoft", "Microsoft.AspNetCore", "OpenIddict" })
        {
            Factory.WithSetting("Logging:LogLevel:" + category, "Trace");
        }
    }

    [Fact]
    public async Task The_handle_and_the_binding_are_in_no_log_line_at_any_level()
    {
        var started = await StartAsync();
        var binding = Browser.Cookies[BindingCookies.NameOf(started.Label)];

        Assert.Contains(Logs.Entries, e => e.Level <= LogLevel.Debug);
        Assert.DoesNotContain(started.Handle, Logs.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(binding, Logs.Text, StringComparison.Ordinal);
    }
}
