using System.Text;
using System.Text.Json;
using Microsoft.Net.Http.Headers;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>
/// The shape of an answer without its secrets (plan 0023, Task 1): what a byte-for-byte pin can hold when the tokens change on every call.
/// Every JSON name and its order, every value except the secret ones (written as their kind), the headers a consumer app reads, and the
/// cookie attributes.
/// </summary>
public static class ContractShape
{
    private static readonly HashSet<string> SecretMembers = new(StringComparer.Ordinal) { "access_token", "refresh_token", "id_token" };

    /// <summary>
    /// A pinned constant with <c>\n</c> line breaks. The constants are raw string literals, which take the line endings of the source
    /// file (CRLF in a Windows checkout, LF on Linux); <see cref="OfAsync"/> always writes <c>\n</c>.
    /// </summary>
    public static string Pinned(string constant) => constant.ReplaceLineEndings("\n");

    public static async Task<string> OfAsync(HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);

        var text = new StringBuilder();
        text.Append((int)response.StatusCode).Append('\n');
        text.Append("content-type: ").Append(response.Content.Headers.ContentType?.ToString() ?? "").Append('\n');
        text.Append("cache-control: ").Append(response.Headers.CacheControl?.ToString() ?? "").Append('\n');
        text.Append("pragma: ").Append(string.Join(",", response.Headers.Pragma.Select(p => p.ToString()))).Append('\n');
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            foreach (var cookie in SetCookieHeaderValue.ParseList(cookies.ToList()))
            {
                cookie.Value = "<value>";
                if (cookie.Expires is not null)
                {
                    cookie.Expires = DateTimeOffset.UnixEpoch;
                }

                text.Append("set-cookie: ").Append(cookie.ToString().Replace("Thu, 01 Jan 1970 00:00:00 GMT", "<date>", StringComparison.Ordinal))
                    .Append('\n');
            }
        }

        var raw = await response.Content.ReadAsStringAsync();
        if (raw.Length > 0)
        {
            using var body = JsonDocument.Parse(raw);
            Walk(body.RootElement, text, secret: false);
        }

        return text.ToString();
    }

    private static void Walk(JsonElement element, StringBuilder text, bool secret)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                text.Append('{');
                var first = true;
                foreach (var property in element.EnumerateObject())
                {
                    text.Append(first ? "" : ",").Append('"').Append(property.Name).Append("\":");
                    Walk(property.Value, text, secret || SecretMembers.Contains(property.Name));
                    first = false;
                }

                text.Append('}');
                break;
            case JsonValueKind.Array:
                text.Append('[');
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    text.Append(index++ == 0 ? "" : ",");
                    Walk(item, text, secret);
                }

                text.Append(']');
                break;
            default:
                if (secret)
                {
                    text.Append('<').Append(element.ValueKind.ToString().ToLowerInvariant()).Append('>');
                }
                else
                {
                    text.Append(element.GetRawText());
                }

                break;
        }
    }
}
