using System.Net;
using System.Text;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0022, B4: which token requests the server's own handlers do not answer, and what they get. A refresh grant with a bogus
/// token sent to the login and provider token endpoints is refused with a code that is not <c>invalid_grant</c> (probed: 400 invalid_request, or signup_disabled on finish); the page's
/// <c>invalid_grant</c> section therefore names the refresh and the company switch only.
/// </summary>
public sealed class InvalidGrantProbeTests : IAsyncLifetime
{
    private readonly AuthAppFactory _factory;
    private HttpClient _client = null!;

    public InvalidGrantProbeTests(PostgresFixture postgres, KeyMaterialFixture keys)
    {
        _factory = new AuthAppFactory(postgres, keys);
    }

    public ValueTask InitializeAsync()
    {
        _client = _factory.CreateClient();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Theory]
    [InlineData("/auth/login", "form")]
    [InlineData("/auth/login", "json")]
    [InlineData("/auth/providers/exchange", "form")]
    [InlineData("/auth/providers/exchange", "json")]
    [InlineData("/auth/providers/link", "form")]
    [InlineData("/auth/providers/finish", "json")]
    public async Task A_refresh_grant_with_a_bogus_token_sent_to_a_token_endpoint_other_than_refresh_is_never_invalid_grant(string path, string kind)
    {
        using HttpContent content = kind == "form"
            ? new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = "bogus" })
            : new StringContent("""{"grant_type":"refresh_token","refresh_token":"bogus"}""", Encoding.UTF8, "application/json");

        using var response = await _client.PostAsync(path, content);

        var raw = await response.Content.ReadAsStringAsync();
        var error = raw.Length > 0 && raw.StartsWith('{') ? JsonDocument.Parse(raw).RootElement.GetProperty("error").GetString() : null;
        Assert.True(error != "invalid_grant", $"{path} {kind}: {(int)response.StatusCode} {raw}");
        Assert.True(response.StatusCode != HttpStatusCode.InternalServerError, $"{path} {kind}: {(int)response.StatusCode} {raw}");
    }
}
