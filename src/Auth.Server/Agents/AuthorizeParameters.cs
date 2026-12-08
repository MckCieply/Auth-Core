using System.Text.Json;

namespace Auth.Server.Agents;

/// <summary>Spec 0023 → Authorization endpoint: the parameters, their sizes, and the scope rule (Decision 15).</summary>
public static class AuthorizeParameters
{
    public const string Approval = "approval";
    public const int MaxQueryBytes = 8192;
    public const int MaxClientId = 512;
    public const int MaxState = 512;
    public const int MaxScope = 512;
    public const int ChallengeLength = 43;

    /// <summary>The OAuth parameters a request is stored with and sent back with, in this order.</summary>
    public static IReadOnlyList<string> Names { get; } =
        ["response_type", "client_id", "redirect_uri", "code_challenge", "code_challenge_method", "state", "resource", "scope"];

    public static bool HasDuplicate(IQueryCollection query)
    {
        ArgumentNullException.ThrowIfNull(query);

        return query.Any(p => p.Value.Count > 1);
    }

    /// <summary>
    /// The permissions a scope asks for: <see langword="null"/> for <c>invalid_scope</c> (a built-in, <c>*</c> or an unknown name). OpenID
    /// Connect names and <c>offline_access</c> are dropped; an absent scope, or one empty after the drop, asks for every product permission.
    /// </summary>
    public static IReadOnlyList<string>? RequestedPermissions(string? scope, IReadOnlyList<string> productPermissions)
    {
        ArgumentNullException.ThrowIfNull(productPermissions);

        var names = (scope ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(n => !AgentScopes.Dropped.Contains(n) && n != AgentScopes.OfflineAccess)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (names.Any(n => !productPermissions.Contains(n, StringComparer.Ordinal)))
        {
            return null;
        }

        return names.Count == 0 ? productPermissions : productPermissions.Where(names.Contains).ToList();
    }

    /// <summary>The OAuth parameters present in the query, as a JSON object (the PendingAgentRequests.Parameters column).</summary>
    public static string Serialize(IQueryCollection query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return JsonSerializer.Serialize(Names.Where(query.ContainsKey).ToDictionary(n => n, n => query[n].ToString(), StringComparer.Ordinal));
    }

    /// <summary>Every OAuth parameter equals the stored one, character for character; a parameter present on one side only differs.</summary>
    public static bool SameAs(string stored, IQueryCollection query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var values = JsonSerializer.Deserialize<Dictionary<string, string>>(stored)!;
        return Names.All(n => values.TryGetValue(n, out var value)
            ? query[n].Count == 1 && string.Equals(query[n].ToString(), value, StringComparison.Ordinal)
            : !query.ContainsKey(n));
    }

    /// <summary>The stored parameters as a query string, in the order of <see cref="Names"/>, each value escaped.</summary>
    public static string ToQueryString(string stored)
    {
        var values = JsonSerializer.Deserialize<Dictionary<string, string>>(stored)!;
        return string.Join("&", Names.Where(values.ContainsKey).Select(n => n + "=" + Uri.EscapeDataString(values[n])));
    }
}
