using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.Server.Email;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;

namespace Auth.Server.Agents;

public sealed record ClientDocument(string Name, string? ClientUri, IReadOnlyList<string> RedirectUris);

/// <summary>
/// Spec 0023 → Client ID Metadata Documents, steps 3 to 5: resolves a metadata-document client id before OpenIddict looks it up. A fresh
/// stored copy is used as it is; an expired or missing one is fetched; a fetch that fails refuses the request (Decision 27).
/// </summary>
public sealed class ClientMetadataResolver(
    AuthDbContext db, AgentClientStore store, ClientMetadataFetcher fetcher, ClientMetadataFlights flights, McpFeature feature, TimeProvider clock)
{
    private static readonly string[] AllowedGrantTypes = ["authorization_code", "refresh_token"];

    /// <summary><see langword="null"/> when the client may be used now; otherwise the error code of the authorization endpoint.</summary>
    public async Task<string?> ResolveAsync(string clientId, string? prefix, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(clientId);

        if (!ClientMetadataUrl.IsValid(clientId))
        {
            return AgentErrors.InvalidClient;
        }

        return await flights.RunAsync(clientId, prefix, cancellationToken);
    }

    /// <summary>The resolve itself, run once at a time per URL by <see cref="ClientMetadataFlights"/>, in a scope of its own.</summary>
    internal async Task<string?> ResolveOnceAsync(string clientId, string? prefix, CancellationToken cancellationToken)
    {
        // Before the cache: with self_registration off a stored copy is no longer a client (spec 0023, The switch). The row stays.
        if (!feature.Option.SelfRegistration)
        {
            return AgentErrors.InvalidClient;
        }

        var now = StorableTime.Now(clock);
        var row = await store.FindByClientIdAsync(clientId, cancellationToken);
        if (row?.MetadataExpiresAt > now)
        {
            return null;
        }

        if (await store.IsHostBlockedAsync(new Uri(clientId).IdnHost, cancellationToken))
        {
            return AgentErrors.InvalidClient;
        }

        if (row is null && await store.CapRefusalAsync(prefix, cancellationToken))
        {
            return AgentErrors.TemporarilyUnavailable;
        }

        if (await fetcher.FetchAsync(clientId, cancellationToken) is not { } fetched
            || Check(fetched.Body, clientId) is not { } document
            || await store.AnyHostBlockedAsync(document.ClientUri is null ? document.RedirectUris : [.. document.RedirectUris, document.ClientUri],
                cancellationToken))
        {
            return AgentErrors.InvalidClient;
        }

        var expiresAt = now + fetched.Lifetime;
        try
        {
            if (row is null)
            {
                if (await store.CreateWithinCapsAsync(
                        new NewAgentClient(clientId, AgentClient.MetadataDocument, document.Name, document.ClientUri, document.RedirectUris, prefix,
                            expiresAt),
                        cancellationToken) is null)
                {
                    return AgentErrors.TemporarilyUnavailable;
                }
            }
            else
            {
                await store.UpdateFromDocumentAsync(row, document, now, expiresAt, cancellationToken);
            }
        }
        catch (Exception exception) when (exception is DbUpdateException or OpenIddictExceptions.ValidationException
                                              or OpenIddictExceptions.ConcurrencyException)
        {
            // Another request stored the same document a moment ago (one fetch, two writers). Its copy is the one to use.
            db.ChangeTracker.Clear();
            return (await store.FindByClientIdAsync(clientId, cancellationToken))?.MetadataExpiresAt > now ? null : AgentErrors.InvalidClient;
        }

        return null;
    }

    /// <summary>Step 3, the document checks. Members other than these are ignored, logo_uri among them.</summary>
    internal static ClientDocument? Check(JsonElement body, string url)
    {
        if (!Text(body, "client_id", out var id) || !string.Equals(id, url, StringComparison.Ordinal)
            || !Text(body, "client_name", out var rawName) || ClientNameRule.Normalize(rawName) is not { } name)
        {
            return null;
        }

        var type = Text(body, "application_type", out var t) ? t : "native";
        if (type is not ("native" or "web")
            || !body.TryGetProperty("redirect_uris", out var redirects) || redirects.ValueKind != JsonValueKind.Array
            || redirects.GetArrayLength() is 0 or > RedirectUriRule.MaxCount
            || redirects.EnumerateArray().Any(r => r.ValueKind != JsonValueKind.String || !RedirectUriRule.IsAllowed(r.GetString()!, type == "web")))
        {
            return null;
        }

        if ((body.TryGetProperty("token_endpoint_auth_method", out var method) && !(method.ValueKind == JsonValueKind.String && method.GetString() == "none"))
            || !SubsetOf(body, "grant_types", AllowedGrantTypes) || !SubsetOf(body, "response_types", ["code"]))
        {
            return null;
        }

        string? clientUri = null;
        if (body.TryGetProperty("client_uri", out _))
        {
            if (!Text(body, "client_uri", out var u) || u.Length > RedirectUriRule.MaxLength
                || !Uri.TryCreate(u, UriKind.Absolute, out var parsed) || parsed.Scheme != Uri.UriSchemeHttps || parsed.UserInfo.Length > 0
                || parsed.Host.EndsWith('.'))
            {
                return null;
            }

            clientUri = u;
        }

        return new ClientDocument(name, clientUri, redirects.EnumerateArray().Select(r => r.GetString()!).ToList());
    }

    private static bool Text(JsonElement body, string name, out string value)
    {
        value = body.TryGetProperty(name, out var member) && member.ValueKind == JsonValueKind.String ? member.GetString()! : null!;
        return value is not null;
    }

    private static bool SubsetOf(JsonElement body, string name, string[] allowed) =>
        !body.TryGetProperty(name, out var values)
        || (values.ValueKind == JsonValueKind.Array
            && values.EnumerateArray().All(v => v.ValueKind == JsonValueKind.String && allowed.Contains(v.GetString(), StringComparer.Ordinal)));
}
