using System.Text.Json;

namespace Auth.Server.Requests;

/// <summary>The body of <c>POST /auth/org/keys</c> by its shape; the rules of each member are judged after (spec 0021).</summary>
/// <param name="Days">The digits of the JSON number as sent, judged by <c>ApiKeyLifetime</c>.</param>
internal sealed record OrgKeyBody(string Label, IReadOnlyList<string> Permissions, string Days);

internal static class OrgKeyBodyReader
{
    /// <summary>
    /// The body, or <see langword="null"/> for <c>invalid_request</c>: not a JSON object of at most 8 KiB (<see cref="JsonObjectBody"/>);
    /// <c>label</c> not a string (a blank one is a label, judged later); <c>permissions</c> not an array of strings; <c>days</c> not a JSON
    /// number written as an integer (<c>7.0</c> and <c>7e0</c> are refused, <c>-0</c> is judged as a lifetime). A string holding an unpaired
    /// surrogate escape is refused here. Members the contract does not name are ignored; of a member sent twice, the last counts.
    /// </summary>
    public static async Task<OrgKeyBody?> ReadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (await JsonObjectBody.ReadObjectAsync(request, cancellationToken) is not { } fields || !fields.TryAnyString("label", out var label))
        {
            return null;
        }

        if (!fields.Root.TryGetProperty("permissions", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var permissions = new List<string>();
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            try
            {
                permissions.Add(item.GetString()!);
            }
            catch (InvalidOperationException)
            {
                return null;   // an unpaired surrogate escape
            }
        }

        if (!fields.Root.TryGetProperty("days", out var days) || days.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        var digits = days.GetRawText();
        return digits.AsSpan().IndexOfAny('.', 'e', 'E') >= 0 ? null : new OrgKeyBody(label, permissions, digits);
    }
}
