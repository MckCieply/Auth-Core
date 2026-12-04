using System.Diagnostics;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → verify step 7 and Decision 5: the refusal reasons take about the same time (criterion 11).</summary>
public sealed class ApiKeyTimingTests(PostgresFixture postgres, KeyMaterialFixture keys) : ApiKeyTestBase(postgres, keys)
{
    private const int Rounds = 60;
    private const int Warmup = 10;

    private int _client;

    /// <summary>A fresh end client for every request (an IPv6 /64 of its own), so the refusal limit never answers.</summary>
    private string NextClient() => $"2001:db8:{Interlocked.Increment(ref _client):x}::1";

    private async Task<double> TimeAsync(string key)
    {
        var started = Stopwatch.GetTimestamp();
        using var response = await VerifyKeyAsync(key, NextClient());
        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        Assert.Equal("{\"active\":false}", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return elapsed;
    }

    [Fact]
    public async Task Unknown_wrong_secret_and_revoked_take_about_the_same_time()
    {
        var org = await CreateCompanyAsync();
        var good = await CreateKeyAsync(org);
        var revoked = await CreateKeyAsync(org);
        await OperatorCli.RunAsync(Factory, "revoke-key", "--key", revoked.Id);
        var wrongSecret = good.Key[..26] + ApiKeyFormat.NewKey().Key[26..];

        var times = new Dictionary<string, List<double>> { ["unknown"] = [], ["wrong_secret"] = [], ["revoked"] = [] };
        for (var round = 0; round < Warmup + Rounds; round++)
        {
            // Interleaved, so that a slow moment of the machine falls on every reason alike.
            var unknown = await TimeAsync(ApiKeyFormat.NewKey().Key);
            var wrong = await TimeAsync(wrongSecret);
            var gone = await TimeAsync(revoked.Key);
            if (round >= Warmup)
            {
                times["unknown"].Add(unknown);
                times["wrong_secret"].Add(wrong);
                times["revoked"].Add(gone);
            }
        }

        var medians = times.ToDictionary(t => t.Key, t => Median(t.Value));
        var ratio = medians.Values.Max() / medians.Values.Min();
        Assert.True(ratio <= 2.0, $"Medians differ by {ratio:F2}x: {string.Join(", ", medians.Select(m => $"{m.Key} {m.Value:F2} ms"))}");
    }

    [Fact]
    public void The_key_hash_and_the_verifier_secret_are_compared_in_fixed_time()
    {
        var verifier = File.ReadAllText(SourceFile("src/Auth.Server/ApiKeys/ApiKeyVerifier.cs"));
        var feature = File.ReadAllText(SourceFile("src/Auth.Server/ApiKeys/ApiKeyFeature.cs"));

        Assert.Equal(2, CountOf(verifier, "CryptographicOperations.FixedTimeEquals("));   // the row's hash, and the dummy hash
        Assert.Equal(1, CountOf(feature, "CryptographicOperations.FixedTimeEquals("));
        foreach (var source in new[] { verifier, feature })
        {
            Assert.DoesNotContain("SequenceEqual", source, StringComparison.Ordinal);
            Assert.DoesNotContain("SecretHash ==", source, StringComparison.Ordinal);
        }
    }

    private static double Median(List<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[(sorted.Count / 2) - 1] + sorted[sorted.Count / 2]) / 2;
    }

    private static int CountOf(string text, string part)
    {
        var count = 0;
        for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static string SourceFile(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Auth-Core.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, relative);
    }
}
