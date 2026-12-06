using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Admin;
using Auth.Server.Api;
using Auth.Server.ApiKeys;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0020 → Audit and logs (criterion 21): every log line of the server and of the command, at every level down to Trace (OpenIddict's
/// included), across create, verify (active, refused, rate-limited, invalid verifier), revoke, the recorder and a key sent as a bearer,
/// holds neither a key, nor its secret part, nor the verifier secret; the command's stderr holds no key.
/// </summary>
public sealed class ApiKeyLogTests : OrgKeyTestBase
{
    private const string ValidationDispatcher = "OpenIddict.Validation.OpenIddictValidationDispatcher";

    public ApiKeyLogTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        // Every category at Trace through the configuration, as an operator would turn it on: this replaces the levels appsettings.json
        // sets for Microsoft.AspNetCore and the two OpenIddict dispatchers, and names the validation dispatcher as well. The host's lines
        // go to Logs (MailTestBase).
        foreach (var category in new[]
        {
            "Default", "Microsoft", "Microsoft.AspNetCore", "Microsoft.EntityFrameworkCore", "OpenIddict",
            "OpenIddict.Server.OpenIddictServerDispatcher", "OpenIddict.Client.OpenIddictClientDispatcher", ValidationDispatcher,
        })
        {
            Factory.WithSetting("Logging:LogLevel:" + category, "Trace");
        }
    }

    [Fact]
    public async Task No_log_line_and_no_stderr_holds_a_key_or_the_verifier_secret()
    {
        var cliLogs = new CapturingLoggerProvider();
        var errors = new List<string>();
        var org = await CreateCompanyAsync();

        // create-key, with every line of the command captured at Trace.
        var created = await OperatorCli.RunWithAsync(
            Factory, TraceInto(cliLogs), "create-key", "--org", org.ToString("D"), "--label", "log test", "--permissions", "reports:read", "--days", "30");
        Assert.Equal(AdminCli.Done, created.Exit);
        errors.Add(created.Error);
        var lines = created.Out.ReplaceLineEndings().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        var id = lines[0]["id ".Length..];
        var key = lines[1]["key ".Length..];
        Assert.StartsWith("authcore_" + id + "_", key, StringComparison.Ordinal);

        var old = await InsertKeyAsync(org, Clock.GetUtcNow().AddMinutes(-1));
        var wrongSecret = key[..26] + ApiKeyFormat.NewKey().Key[26..];
        var wrongVerifier = "wrong-verifier-" + Guid.NewGuid().ToString("N");
        var limited = Enumerable.Range(0, 11).Select(_ => ApiKeyFormat.NewKey().Key).ToList();

        // Verify: active, refused (wrong secret, malformed, expired), rate-limited, invalid verifier (wrong and missing).
        using (var active = await VerifyKeyAsync(key))
        {
            Assert.Equal(HttpStatusCode.OK, active.StatusCode);
        }

        (await VerifyKeyAsync(wrongSecret)).Dispose();
        (await VerifyKeyAsync("authcore_" + id)).Dispose();
        (await VerifyKeyAsync(old.Key)).Dispose();
        foreach (var wrong in limited)
        {
            (await VerifyKeyAsync(wrong, clientIp: "203.0.113.77")).Dispose();
        }

        using (var refused = await VerifyKeyAsync(key, clientIp: "203.0.113.77"))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);   // the refusal limit, a valid key included
        }

        using (var wrongHeader = await VerifyAsync(new { key, client_ip = EndClient }, [wrongVerifier]))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, wrongHeader.StatusCode);
        }

        using (var noHeader = await VerifyAsync(new { key, client_ip = EndClient }, []))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, noHeader.StatusCode);
        }

        // The key as a bearer on two endpoints for people.
        foreach (var path in new[] { OrgEndpoints.MePath, OrgEndpoints.OrgPath })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
            using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        // revoke-key: by id, and with the whole key pasted in place of the id.
        var revoked = await OperatorCli.RunWithAsync(Factory, TraceInto(cliLogs), "revoke-key", "--key", id);
        Assert.Equal(AdminCli.Done, revoked.Exit);
        errors.Add(revoked.Error);
        var pasted = await OperatorCli.RunWithAsync(Factory, TraceInto(cliLogs), "revoke-key", "--key", key);
        Assert.NotEqual(AdminCli.Done, pasted.Exit);
        errors.Add(pasted.Error);
        Assert.DoesNotContain(key, pasted.Out, StringComparison.Ordinal);
        Assert.Equal(AdminCli.Refused, pasted.Exit);
        Assert.Contains("hint: that is a whole key, not its id: pass the 16 characters after authcore_", pasted.Error, StringComparison.Ordinal);
        Assert.DoesNotContain(key, pasted.Error, StringComparison.Ordinal);

        // The recorder.
        Assert.Equal(1, await Factory.Services.GetRequiredService<ApiKeyExpiryRecorder>().RecordOnceAsync(TestContext.Current.CancellationToken));

        // The capture reached below Information, on both sides, and OpenIddict's lines are in it.
        Assert.Contains(Logs.Entries, e => e.Level <= LogLevel.Debug);
        Assert.Contains(Logs.Entries, e => e.Category.StartsWith("OpenIddict.", StringComparison.Ordinal));
        Assert.Contains(cliLogs.Entries, e => e.Level <= LogLevel.Debug);

        var secrets = new List<string> { Factory.VerifierSecret, wrongVerifier };
        foreach (var whole in limited.Append(key).Append(old.Key).Append(wrongSecret))
        {
            secrets.Add(whole);
            secrets.Add(whole[26..]);
        }

        foreach (var (where, text) in new[] { ("server log", Logs.Text), ("command log", cliLogs.Text), ("command stderr", string.Join('\n', errors)) })
        {
            foreach (var secret in secrets)
            {
                Assert.False(text.Contains(secret, StringComparison.Ordinal), $"The {where} holds a key, a secret part or the verifier secret.");
            }
        }
    }

    /// <summary>The command's lines at every level into <paramref name="logs"/> (a rule of its own provider wins over the command's rules).</summary>
    private static Action<WebApplicationBuilder> TraceInto(CapturingLoggerProvider logs) => builder =>
    {
        builder.Logging.AddProvider(logs);
        builder.Logging.AddFilter<CapturingLoggerProvider>((string?)null, LogLevel.Trace);
    };

    [Fact]
    public async Task A_key_pasted_into_the_revocation_path_is_logged_only_by_asp_net_core()   // spec 0021, criterion 13, Decision 17
    {
        var (_, _, session) = await AdminAsync();
        var key = (await CreatedAsync(session)).GetProperty("key").GetString()!;

        using (var response = await KeysAsync(HttpMethod.Delete, KeysPath + "/" + key, session))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        var holding = Logs.Entries.Where(e => e.Message.Contains(key[26..], StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(holding);   // at Trace, ASP.NET Core's request lines carry the path: the residual risk of Decision 17
        Assert.All(holding, e => Assert.StartsWith("Microsoft.AspNetCore", e.Category, StringComparison.Ordinal));
    }

    [Fact]
    public async Task No_log_line_of_the_key_managers_flows_holds_a_key()   // spec 0021, criterion 16
    {
        var (_, _, session) = await AdminAsync();
        var created = await CreatedAsync(session);
        var id = created.GetProperty("id").GetString()!;
        var key = created.GetProperty("key").GetString()!;
        (await KeysAsync(HttpMethod.Get, KeysPath, session)).Dispose();
        foreach (var (body, _) in OrgKeyCreateTests.RefusedBodies)
        {
            (await KeysRawAsync(HttpMethod.Post, KeysPath, session, body)).Dispose();
        }

        (await KeysAsync(HttpMethod.Delete, KeysPath + "/" + id, session)).Dispose();

        Assert.Contains(Logs.Entries, e => e.Level <= LogLevel.Debug);   // the capture reached below Information
        Assert.DoesNotContain(key[26..], Logs.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(key, Logs.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(Factory.VerifierSecret, Logs.Text, StringComparison.Ordinal);
        foreach (var secret in SecretsOf(key))
        {
            Assert.DoesNotContain(secret, Logs.Text, StringComparison.Ordinal);
        }
    }
}
