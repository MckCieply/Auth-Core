using System.Net.Http.Headers;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>Helpers of the spec 0023 tests (plan 0023). Later tasks add the flow helpers here.</summary>
public static class McpHost
{
    /// <summary>The paths of spec 0023, each with the unmapped path whose answer it must give while the feature is off.</summary>
    public static readonly (string Path, string Unmapped)[] OffPaths =
    [
        ("/auth/oauth/authorize", "/auth/no-such-path"),
        ("/auth/oauth/token", "/auth/no-such-path"),
        ("/auth/oauth/token/", "/auth/no-such-path"),
        ("/auth/oauth/authorize/", "/auth/no-such-path"),
        ("/auth/.well-known/openid-configuration/", "/auth/no-such-path"),
        ("/.well-known/oauth-authorization-server/auth/", "/.well-known/no-such-path"),
        ("/.well-known/openid-configuration/auth/", "/.well-known/no-such-path"),
        ("/auth/oauth/register", "/auth/no-such-path"),
        ("/auth/oauth/register/", "/auth/no-such-path"),
        ("/auth/oauth/requests/abc", "/auth/no-such-path"),
        ("/auth/oauth/requests/abc/approve", "/auth/no-such-path"),
        ("/auth/oauth/requests/abc/deny", "/auth/no-such-path"),
        ("/auth/account/agents", "/auth/no-such-path"),
        ("/auth/account/agents/abc", "/auth/no-such-path"),
        ("/auth/org/agents", "/auth/org/no-such-path"),
        ("/auth/org/agents/abc", "/auth/org/no-such-path"),
        ("/auth/.well-known/openid-configuration", "/auth/no-such-path"),
        ("/.well-known/oauth-authorization-server/auth", "/.well-known/no-such-path"),
        ("/.well-known/openid-configuration/auth", "/.well-known/no-such-path"),
    ];

    public static readonly HttpMethod[] Methods = [HttpMethod.Get, HttpMethod.Post, HttpMethod.Delete, HttpMethod.Options];

    /// <summary>What an unmapped answer is made of: status, the headers a client reads, the body.</summary>
    public static async Task<string> FingerprintAsync(HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);

        var headers = string.Join(
            "\n",
            response.Headers.Concat(response.Content.Headers)
                .Where(h => h.Key is not ("Date" or "Content-Length"))
                .OrderBy(h => h.Key, StringComparer.Ordinal)
                .Select(h => h.Key + ": " + string.Join(",", h.Value)));
        return $"{(int)response.StatusCode}\n{headers}\n{await response.Content.ReadAsStringAsync()}";
    }

    public const string FormType = "application/x-www-form-urlencoded";
    public const string JsonType = "application/json";

    /// <summary>The body each path is sent in the off matrix: a form to the token path, JSON to every other path.</summary>
    public static (string Body, string ContentType) BodyFor(string path) =>
        path.StartsWith("/auth/oauth/token", StringComparison.Ordinal)
            ? ("grant_type=authorization_code&code=x&client_id=y&redirect_uri=http%3A%2F%2F127.0.0.1%2Fcb&code_verifier=z", FormType)
            : ("""{"client_name":"x","redirect_uris":["http://127.0.0.1/cb"]}""", JsonType);

    public static HttpRequestMessage Request(HttpMethod method, string path, string? accessToken, string? body, string? contentType = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        if (body is not null)
        {
            ArgumentNullException.ThrowIfNull(contentType);
            request.Content = new StringContent(body, System.Text.Encoding.UTF8, contentType);
        }

        return request;
    }
}
