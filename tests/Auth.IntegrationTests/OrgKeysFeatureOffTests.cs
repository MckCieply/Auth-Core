using System.Net.Http.Headers;
using System.Text;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Tenancy;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0021, criterion 1: with keys off (the default manifest), the paths of the key manager answer as any unknown path of the company
/// API, with and without a valid token, and nothing names <c>keys:manage</c>.
/// </summary>
public sealed class OrgKeysFeatureOffTests(PostgresFixture postgres, KeyMaterialFixture keys) : TenancyTestBase(postgres, keys)
{
    private const string Unmapped = "/auth/org/no-such-path";

    private static readonly string[] Methods = ["GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS"];

    private async Task<HttpResponseMessage> SendAsync(string method, string path, string? token)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (method is "POST" or "PUT" or "PATCH")
        {
            request.Content = new StringContent("""{"label":"a","permissions":["reports:read"],"days":7}""", Encoding.UTF8, "application/json");
        }

        return await Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Every_method_on_both_paths_answers_as_an_unknown_path()
    {
        var (_, _, token) = await CompanyWithAdminAsync();

        foreach (var path in new[] { "/auth/org/keys", "/auth/org/keys/abcdefghijklmnop" })
        {
            foreach (var method in Methods)
            {
                foreach (var bearer in new[] { null, token })
                {
                    using var keysAnswer = await SendAsync(method, path, bearer);
                    using var unknown = await SendAsync(method, Unmapped, bearer);

                    Assert.Equal(await ResponseFingerprint.OfAsync(unknown), await ResponseFingerprint.OfAsync(keysAnswer));
                }
            }
        }
    }

    [Fact]
    public async Task Nothing_names_keys_manage()
    {
        var (_, _, token) = await CompanyWithAdminAsync();

        using var roles = await TenancyApi.Get(Client, "/auth/org/roles", token);
        var catalog = (await TenancyApi.ReadOkAsync(roles)).GetProperty("catalog");
        using var me = await TenancyApi.Get(Client, "/auth/me", token);
        var permissions = (await TenancyApi.ReadOkAsync(me)).GetProperty("permissions");
        var document = await Client.GetStringAsync("/auth/openapi/v1.json", TestContext.Current.CancellationToken);

        Assert.DoesNotContain(PermissionCatalog.KeysManage, catalog.EnumerateArray().Select(c => c.GetString()));
        Assert.DoesNotContain(PermissionCatalog.KeysManage, permissions.EnumerateArray().Select(p => p.GetString()));
        Assert.DoesNotContain(PermissionCatalog.KeysManage, document, StringComparison.Ordinal);
        Assert.DoesNotContain("org/keys", document, StringComparison.Ordinal);
    }
}
