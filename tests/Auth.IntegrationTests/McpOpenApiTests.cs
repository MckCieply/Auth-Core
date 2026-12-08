using System.Net.Http.Json;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 27; the feature-off document is OpenApiSnapshotTests'.</summary>
public sealed class McpOpenApiTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    public static TheoryData<string, string, int[]> Operations => new()
    {
        { "/auth/oauth/requests/{handle}", "get", [200, 401, 403, 404] },
        { "/auth/oauth/requests/{handle}/approve", "post", [200, 400, 401, 403, 404] },
        { "/auth/oauth/requests/{handle}/deny", "post", [200, 401, 403, 404] },
        { "/auth/account/agents", "get", [200, 401] },
        { "/auth/account/agents/{id}", "delete", [204, 401, 404] },
        { "/auth/org/agents", "get", [200, 401, 403] },
        { "/auth/org/agents/{id}", "delete", [204, 401, 403, 404] },
        { "/auth/oauth/register", "post", [201, 400, 503] },
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task The_document_lists_each_operation_with_its_answers(string path, string method, int[] statuses)
    {
        var document = await Client.GetFromJsonAsync<JsonElement>("/auth/openapi/v1.json", TestContext.Current.CancellationToken);

        var operation = document.GetProperty("paths").GetProperty(path).GetProperty(method);
        foreach (var status in statuses)
        {
            Assert.True(operation.GetProperty("responses").TryGetProperty(status.ToString(System.Globalization.CultureInfo.InvariantCulture), out _),
                $"{method} {path} lacks {status}");
        }
    }

    [Theory]
    [InlineData("/auth/oauth/requests/{handle}", "get", "401", "session_required")]
    [InlineData("/auth/oauth/requests/{handle}/approve", "post", "401", "session_required")]
    [InlineData("/auth/oauth/requests/{handle}/deny", "post", "401", "session_required")]
    [InlineData("/auth/oauth/register", "post", "429", "too_many_attempts")]
    public async Task The_document_names_the_code_the_endpoint_answers(string path, string method, string status, string code)
    {
        var document = await Client.GetFromJsonAsync<JsonElement>("/auth/openapi/v1.json", TestContext.Current.CancellationToken);

        var description = document.GetProperty("paths").GetProperty(path).GetProperty(method).GetProperty("responses").GetProperty(status)
            .GetProperty("description").GetString()!;

        Assert.Contains(code, description, StringComparison.Ordinal);
        Assert.DoesNotContain("too_many_requests", description, StringComparison.Ordinal);   // register answers in the OAuth shape
    }

    [Fact]
    public async Task The_protocol_endpoints_are_not_in_the_document()
    {
        var paths = (await Client.GetFromJsonAsync<JsonElement>("/auth/openapi/v1.json", TestContext.Current.CancellationToken))
            .GetProperty("paths").EnumerateObject().Select(p => p.Name).ToList();

        Assert.DoesNotContain("/auth/oauth/authorize", paths);
        Assert.DoesNotContain("/auth/oauth/token", paths);
        Assert.DoesNotContain(paths, p => p.Contains(".well-known/oauth-", StringComparison.Ordinal));   // the JWKS of the person flows is documented
    }
}
