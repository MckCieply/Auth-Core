using System.Text;
using System.Text.Json;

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
}
