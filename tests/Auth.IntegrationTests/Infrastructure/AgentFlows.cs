using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>The agent's side of spec 0023's flows, for the tests (plan 0023). Later tasks add authorize, consent and token helpers.</summary>
public static class AgentFlows
{
    public const string LoopbackRedirect = "http://127.0.0.1/callback";

    public static string RegistrationBody(
        string name = "Test agent", string[]? redirects = null, string? applicationType = "native", string? clientUri = null) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["client_name"] = name,
            ["redirect_uris"] = redirects ?? [LoopbackRedirect],
            ["application_type"] = applicationType,
            ["client_uri"] = clientUri,
        }.Where(p => p.Value is not null).ToDictionary());

    public static async Task<(HttpResponseMessage Response, JsonElement Body)> RegisterAsync(HttpClient client, string? body = null, string? address = null, string path = "/auth/oauth/register")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(body ?? RegistrationBody(), Encoding.UTF8, "application/json"),
        };
        if (address is not null)
        {
            request.Headers.Add(AuthAppFactory.RemoteAddressHeader, address);
        }

        var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    /// <summary>A PKCE verifier: 32 random bytes, base64url, 43 characters (RFC 7636 section 4.1).</summary>
    public static string NewVerifier() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static string ChallengeOf(string verifier) => Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    /// <summary>A client that does not follow redirects and keeps no cookies: the test reads every Location and Set-Cookie itself.</summary>
    public static HttpClient NoRedirectClient(AuthAppFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false, AllowAutoRedirect = false });

    /// <summary>Asserts a 302 to the consent URL whose query is only ?error=, and returns the code.</summary>
    public static string ConsentErrorOf(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        Assert.StartsWith(AuthAppFactory.McpConsentUrl + "?error=", location, StringComparison.Ordinal);
        Assert.DoesNotContain("127.0.0.1", location, StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(new Uri(location).Query);
        Assert.Equal(["error"], query.Keys);
        return query["error"].ToString();
    }

    /// <summary>Asserts a 302 to the consent URL with only ?request=, and returns the handle.</summary>
    public static string HandleOf(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        Assert.StartsWith(AuthAppFactory.McpConsentUrl + "?request=", location, StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(new Uri(location).Query);
        Assert.Equal(["request"], query.Keys);
        return query["request"].ToString();
    }

    /// <summary>Path and query of a URL on the test host (the issuer's host is not the test server's).</summary>
    public static string PathAndQuery(string url) => new Uri(url).PathAndQuery;

    /// <summary>Asserts a 302 to the client's redirect URI and returns its query.</summary>
    public static Dictionary<string, Microsoft.Extensions.Primitives.StringValues> ClientAnswerOf(HttpResponseMessage response, string? redirectUri)
    {
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        Assert.StartsWith(redirectUri! + "?", location, StringComparison.Ordinal);
        return QueryHelpers.ParseQuery(new Uri(location).Query);
    }

    public static string ErrorOf(HttpResponseMessage response)
    {
        var body = response.Content.ReadFromJsonAsync<JsonElement>().GetAwaiter().GetResult();
        return body.GetProperty("error").GetString()!;
    }
}

/// <summary>The query of an authorization request. Null members are left out; Extra is appended as given (duplicates included).</summary>
public sealed record AuthorizeQuery(
    string ClientId,
    string? RedirectUri,
    string? CodeChallenge,
    string? ResponseType = "code",
    string? CodeChallengeMethod = "S256",
    string? Resource = AuthAppFactory.McpResource,
    string? Scope = null,
    string? State = "state-1",
    string? Verifier = null,
    IReadOnlyList<KeyValuePair<string, string>>? Extra = null)
{
    public override string ToString()
    {
        var pairs = new List<KeyValuePair<string, string?>>
        {
            new("response_type", ResponseType), new("client_id", ClientId), new("redirect_uri", RedirectUri),
            new("code_challenge", CodeChallenge), new("code_challenge_method", CodeChallengeMethod), new("state", State),
            new("resource", Resource), new("scope", Scope),
        };
        pairs.AddRange((Extra ?? []).Select(p => new KeyValuePair<string, string?>(p.Key, p.Value)));
        return "?" + string.Join("&", pairs.Where(p => p.Value is not null)
            .Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value!)));
    }
}

/// <summary>A browser's cookie jar for the auth_ar_* and auth_rt cookies (plan 0023). Paths are honoured; expired cookies are dropped.</summary>
public sealed class AgentBrowser
{
    private readonly Dictionary<string, (string Value, string Path)> _cookies = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, string> Cookies => _cookies.ToDictionary(c => c.Key, c => c.Value.Value);

    public IEnumerable<string> BindingCookies => _cookies.Keys.Where(k => k.StartsWith("auth_ar_", StringComparison.Ordinal));

    public void Set(string name, string value, string path = "/auth") => _cookies[name] = (value, path);

    public void Remove(string name) => _cookies.Remove(name);

    public void Apply(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var values))
        {
            return;
        }

        foreach (var cookie in SetCookieHeaderValue.ParseList(values.ToList()))
        {
            var gone = cookie.Value.Length == 0 || cookie.Expires < DateTimeOffset.UtcNow || cookie.MaxAge <= TimeSpan.Zero;
            if (gone)
            {
                _cookies.Remove(cookie.Name.ToString());
            }
            else
            {
                _cookies[cookie.Name.ToString()] = (cookie.Value.ToString(), cookie.Path.HasValue ? cookie.Path.ToString() : "/");
            }
        }
    }

    public void AddTo(HttpRequestMessage request)
    {
        var path = request.RequestUri!.IsAbsoluteUri ? request.RequestUri.AbsolutePath : request.RequestUri.OriginalString.Split('?')[0];
        var sent = _cookies.Where(c => path.StartsWith(c.Value.Path, StringComparison.Ordinal)).Select(c => c.Key + "=" + c.Value.Value).ToList();
        if (sent.Count > 0)
        {
            request.Headers.Add("Cookie", string.Join("; ", sent));
        }
    }
}
