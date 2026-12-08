using System.Security.Cryptography;
using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.Server.Network;
using System.Text.Json.Serialization;
using Microsoft.Net.Http.Headers;

namespace Auth.Server.Agents;

/// <summary>The body of the registration request, for the description: the handler reads the members itself.</summary>
public sealed record RegistrationRequest(
    [property: JsonPropertyName("client_name")] string ClientName,
    [property: JsonPropertyName("redirect_uris")] IReadOnlyList<string> RedirectUris,
    [property: JsonPropertyName("application_type")] string ApplicationType,
    [property: JsonPropertyName("client_uri"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ClientUri = null,
    [property: JsonPropertyName("grant_types"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? GrantTypes = null,
    [property: JsonPropertyName("response_types"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? ResponseTypes = null);

/// <summary>The 201 answer of the registration, for the description.</summary>
public sealed record RegistrationResponse(
    [property: JsonPropertyName("client_id")] string ClientId,
    [property: JsonPropertyName("client_id_issued_at")] long ClientIdIssuedAt,
    [property: JsonPropertyName("client_name")] string ClientName,
    [property: JsonPropertyName("redirect_uris")] IReadOnlyList<string> RedirectUris,
    [property: JsonPropertyName("application_type")] string ApplicationType,
    [property: JsonPropertyName("grant_types")] IReadOnlyList<string> GrantTypes,
    [property: JsonPropertyName("response_types")] IReadOnlyList<string> ResponseTypes,
    [property: JsonPropertyName("token_endpoint_auth_method")] string TokenEndpointAuthMethod);

/// <summary>Spec 0023 → Dynamic registration (RFC 7591): anonymous, JSON, 8 KiB. Writes no audit row (Decision 18); one information log line.</summary>
public static partial class RegistrationEndpoint
{
    private const int MaxBody = 8 * 1024;
    private static readonly string[] AllowedGrantTypes = ["authorization_code", "refresh_token"];
    private static readonly string[] AllowedResponseTypes = ["code"];

    public static async Task<IResult> HandleAsync(
        HttpContext http, AgentClientStore store, TimeProvider clock, ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(store);

        // RFC 7591 has no 415: a body that is not JSON is invalid_client_metadata. (A charset other than UTF-8 never gets here:
        // JsonCharsetGuard answers it first, as on every path under /auth.)
        if (!IsJson(http.Request.ContentType) || await ReadBodyAsync(http) is not { } body || body.ValueKind != JsonValueKind.Object)
        {
            return Metadata("The body must be a JSON object of at most 8 KiB.");
        }

        if (!TryStrings(body, "redirect_uris", out var redirects) || redirects.Count is 0 or > RedirectUriRule.MaxCount)
        {
            return redirects is null ? Metadata("redirect_uris must be an array of strings.") : Redirect("A client has 1 to 5 redirect URIs.");
        }

        var type = body.TryGetProperty("application_type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        if (type is not ("native" or "web"))
        {
            return Metadata("application_type must be native or web.");
        }

        if (redirects.Any(r => !RedirectUriRule.IsAllowed(r, type == "web")))
        {
            return Redirect("Each redirect URI is https, or http on 127.0.0.1, [::1] or localhost; no fragment, no user info.");
        }

        var name = body.TryGetProperty("client_name", out var n) && n.ValueKind == JsonValueKind.String ? ClientNameRule.Normalize(n.GetString()) : null;
        if (name is null)
        {
            return Metadata("client_name must be 1 to 100 characters, without control or bidirectional characters.");
        }

        string? clientUri = null;
        if (body.TryGetProperty("client_uri", out var u))
        {
            clientUri = u.ValueKind == JsonValueKind.String ? u.GetString() : null;
            if (clientUri is null || clientUri.Length > RedirectUriRule.MaxLength || !Uri.TryCreate(clientUri, UriKind.Absolute, out var parsed)
                || parsed.Scheme != Uri.UriSchemeHttps || parsed.UserInfo.Length > 0 || parsed.Host.EndsWith('.'))
            {
                return Metadata("client_uri must be an https URL.");
            }
        }

        if (!SubsetOf(body, "grant_types", AllowedGrantTypes) || !SubsetOf(body, "response_types", AllowedResponseTypes))
        {
            return Metadata("grant_types and response_types allow authorization_code, refresh_token and code only.");
        }

        if (await store.AnyHostBlockedAsync(clientUri is null ? redirects : [.. redirects, clientUri], http.RequestAborted))
        {
            return Metadata("This client cannot be registered.");
        }

        var prefix = ClientAddress.PartitionOf(http);
        if (await store.CapRefusalAsync(prefix, http.RequestAborted))
        {
            return OAuthResults.Unavailable();
        }

        var clientId = NewClientId();
        await store.CreateAsync(new NewAgentClient(clientId, AgentClient.Dynamic, name, clientUri, redirects, prefix, null), http.RequestAborted);
        var logger = loggers.CreateLogger("Auth.Server.Agents.Registration");
        LogRegistered(logger, clientId);

        return OAuthResults.Json(StatusCodes.Status201Created, new Dictionary<string, object>
        {
            ["client_id"] = clientId,
            ["client_id_issued_at"] = clock.GetUtcNow().ToUnixTimeSeconds(),
            ["client_name"] = name,
            ["redirect_uris"] = redirects,
            ["application_type"] = type,
            ["grant_types"] = AllowedGrantTypes,
            ["response_types"] = AllowedResponseTypes,
            ["token_endpoint_auth_method"] = "none",
        });
    }

    /// <summary>24 characters of a-z0-9 from a CSPRNG (about 124 bits).</summary>
    internal static string NewClientId() => RandomNumberGenerator.GetString("abcdefghijklmnopqrstuvwxyz0123456789", 24);

    private static bool IsJson(string? contentType) =>
        MediaTypeHeaderValue.TryParse(contentType, out var parsed)
        && string.Equals(parsed.MediaType.Value, "application/json", StringComparison.OrdinalIgnoreCase);

    private static IResult Metadata(string description) =>
        OAuthResults.Error(StatusCodes.Status400BadRequest, AgentErrors.InvalidClientMetadata, description);

    private static IResult Redirect(string description) =>
        OAuthResults.Error(StatusCodes.Status400BadRequest, AgentErrors.InvalidRedirectUri, description);

    private static async Task<JsonElement?> ReadBodyAsync(HttpContext http)
    {
        if (http.Request.ContentLength is > MaxBody)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int read;
        while ((read = await http.Request.Body.ReadAsync(chunk, http.RequestAborted)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxBody)
            {
                return null;
            }
        }

        try
        {
            using var document = JsonDocument.Parse(buffer.ToArray(), new JsonDocumentOptions { MaxDepth = 8 });
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryStrings(JsonElement body, string name, out List<string> values)
    {
        values = null!;
        if (!body.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array
            || array.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.String))
        {
            return false;
        }

        values = array.EnumerateArray().Select(e => e.GetString()!).ToList();
        return true;
    }

    private static bool SubsetOf(JsonElement body, string name, string[] allowed) =>
        !body.TryGetProperty(name, out _) || (TryStrings(body, name, out var values) && values.All(v => allowed.Contains(v, StringComparer.Ordinal)));

    [LoggerMessage(Level = LogLevel.Information, Message = "An agent client registered itself: {ClientId}.")]
    private static partial void LogRegistered(ILogger logger, string clientId);
}
