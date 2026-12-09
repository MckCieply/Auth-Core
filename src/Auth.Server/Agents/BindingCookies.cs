using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Authorization endpoint, step 2: one auth_ar_&lt;label&gt; cookie per request, at most 5 per browser. The cookie path is
/// /auth/oauth, so it reaches the approval API and the second arrival and nothing else; auth_rt (Path=/auth) is never read or written here.
/// </summary>
public static class BindingCookies
{
    public const string Prefix = "auth_ar_";
    public const string Path = "/auth/oauth";
    public const int MaxPerBrowser = 5;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public static string NameOf(string label) => Prefix + label;

    public static CookieOptions Options(bool development) => new()
    {
        HttpOnly = true,
        Secure = !development,
        SameSite = SameSiteMode.Lax,
        Path = Path,
        MaxAge = Lifetime,
        IsEssential = true,
    };

    public static string? ValueOf(HttpRequest request, string label)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Cookies.TryGetValue(NameOf(label), out var value) ? value : null;
    }

    /// <summary>Whether this browser carries the binding cookie of <paramref name="pending"/> (the one check Tasks 13 and 14 share).</summary>
    public static bool IsOwnedBy(HttpRequest request, PendingAgentRequest pending)
    {
        ArgumentNullException.ThrowIfNull(pending);
        return AgentSecrets.Matches(ValueOf(request, pending.CookieLabel), pending.BindingHash);
    }

    public static void Delete(HttpResponse response, string label, bool development)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Cookies.Delete(NameOf(label), new CookieOptions { HttpOnly = true, Secure = !development, SameSite = SameSiteMode.Lax, Path = Path });
    }

    /// <summary>
    /// Keeps the cookies whose request is undecided and unexpired, or decided with a ticket that is unconsumed and unexpired; of those, the
    /// 4 newest. Every other auth_ar_* cookie the request carried is deleted. The requests themselves are not changed.
    /// </summary>
    public static async Task CleanUpAsync(HttpContext http, AuthDbContext db, DateTimeOffset now, bool development, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(db);

        var labels = http.Request.Cookies.Keys
            .Where(k => k.StartsWith(Prefix, StringComparison.Ordinal))
            .Select(k => k[Prefix.Length..])
            .ToList();
        if (labels.Count == 0)
        {
            return;
        }

        var wellFormed = labels.Where(AgentSecrets.IsLabel).ToList();
        var keep = await db.PendingAgentRequests.AsNoTracking()
            .Where(r => wellFormed.Contains(r.CookieLabel)
                && ((r.Decision == null && r.ExpiresAt > now)
                    || (r.Decision != null && r.TicketHash != null && r.ConsumedAt == null && r.TicketExpiresAt > now)))
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)   // UUIDv7: time-ordered, so two requests of one instant still keep a stable order
            .Select(r => r.CookieLabel)
            .Take(MaxPerBrowser - 1)
            .ToListAsync(cancellationToken);
        foreach (var label in labels.Except(keep, StringComparer.Ordinal))
        {
            Delete(http.Response, label, development);
        }
    }
}
