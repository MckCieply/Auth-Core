using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0023, criterion 1: with the feature off, every path of the spec answers exactly as the unmapped path of its prefix, for GET, POST,
/// DELETE and OPTIONS, with and without a token; the token path never gets UnhandledTokenRequestGuard's 400; no auth_ar_ cookie.
/// </summary>
public sealed class McpFeatureOffTests(PostgresFixture postgres, KeyMaterialFixture keys) : SessionTestBase(postgres, keys)
{
    public static TheoryData<string> Manifests => new()
    {
        AuthAppFactory.DefaultManifest,
        AuthAppFactory.DefaultManifest + "\nmcp:\n  enabled: false\n",
    };

    [Theory]
    [MemberData(nameof(Manifests))]
    public async Task Every_path_answers_as_its_unmapped_path(string manifest)
    {
        Factory.WithManifest(manifest)
            .WithSetting(McpSettings.ResourcesKey + ":0", AuthAppFactory.McpResource)
            .WithSetting(McpSettings.ConsentUrlKey, AuthAppFactory.McpConsentUrl);
        var session = await SessionApi.LoginAsync(Client, Factory);

        foreach (var (path, unmapped) in McpHost.OffPaths)
        {
            foreach (var method in McpHost.Methods)
            {
                foreach (var token in new[] { null, session.AccessToken })
                {
                    var (shaped, contentType) = McpHost.BodyFor(path);
                    foreach (var body in new[] { null, shaped })
                    {
                        // The unmapped path gets the same body and type as the path it stands for, so only the path differs.
                        using var expected = await Client.SendAsync(McpHost.Request(method, unmapped, token, body, contentType));
                        using var actual = await Client.SendAsync(McpHost.Request(method, path, token, body, contentType));

                        Assert.True(
                            await McpHost.FingerprintAsync(expected) == await McpHost.FingerprintAsync(actual),
                            $"{method} {path} (token: {token is not null}, body: {body is not null}) differs from {unmapped}");
                        Assert.False(actual.Headers.TryGetValues("Set-Cookie", out var cookies)
                            && cookies.Any(c => c.StartsWith("auth_ar_", StringComparison.Ordinal)));
                    }
                }
            }
        }
    }

    [Fact]
    public async Task The_authorize_path_with_a_full_query_answers_as_unmapped()
    {
        const string query = "?response_type=code&client_id=x&redirect_uri=http%3A%2F%2F127.0.0.1%2Fcb&code_challenge=abc&code_challenge_method=S256";

        using var expected = await Client.GetAsync("/auth/no-such-path" + query);
        using var actual = await Client.GetAsync("/auth/oauth/authorize" + query);

        Assert.Equal(await McpHost.FingerprintAsync(expected), await McpHost.FingerprintAsync(actual));
    }

    [Fact]
    public async Task The_openapi_document_equals_the_feature_off_document()
    {
        // 0022's OpenApiSnapshotTests pins the committed snapshot on a Production host; here: the Development document of a host with the
        // block off equals the one of a host without the block. Each factory has its own manifest file, and each is configured before its
        // first request, so the two hosts are built from two configurations.
        const string offBlock = "\nmcp:\n  enabled: false\n";
        await using var without = new AuthAppFactory(Postgres, Keys);
        await using var off = new AuthAppFactory(Postgres, Keys).WithManifest(AuthAppFactory.DefaultManifest + offBlock);
        await using var on = new AuthAppFactory(Postgres, Keys).WithMcp();
        using var withoutClient = SessionApi.CreateClient(without);
        using var offClient = SessionApi.CreateClient(off);
        using var onClient = SessionApi.CreateClient(on);

        // The hosts read their own manifests: the control host reads the block as on, so the off host's "off" is its block, not a default.
        Assert.DoesNotContain("mcp:", await File.ReadAllTextAsync(without.ManifestPath), StringComparison.Ordinal);
        Assert.EndsWith(offBlock, await File.ReadAllTextAsync(off.ManifestPath), StringComparison.Ordinal);
        Assert.True(on.Services.GetRequiredService<McpFeature>().Requested);
        Assert.False(off.Services.GetRequiredService<McpFeature>().Requested);
        Assert.False(without.Services.GetRequiredService<McpFeature>().Requested);

        Assert.Equal(await withoutClient.GetStringAsync(DocumentUrl), await offClient.GetStringAsync(DocumentUrl));
    }

    private const string DocumentUrl = "/auth/openapi/v1.json";
}
