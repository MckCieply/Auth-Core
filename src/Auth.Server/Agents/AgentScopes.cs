using Auth.Server.Tenancy;

namespace Auth.Server.Agents;

/// <summary>Spec 0023 → Server metadata and Authorization endpoint: what an agent may be granted.</summary>
public static class AgentScopes
{
    public const string OfflineAccess = "offline_access";

    /// <summary>The OpenID Connect names an agent may send; dropped, never granted, shown or echoed.</summary>
    public static readonly IReadOnlySet<string> Dropped = new HashSet<string>(StringComparer.Ordinal) { "openid", "profile", "email", "address", "phone" };

    /// <summary>
    /// A scope without <c>offline_access</c> and the OpenID Connect names, names kept in order and once; <see langword="null"/> when
    /// it is empty after the drop. A scope of spaces only names nothing and is returned as it is.
    /// </summary>
    public static string? WithoutDropped(string scope)
    {
        ArgumentNullException.ThrowIfNull(scope);

        var names = scope.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (names.Length == 0)
        {
            return scope;
        }

        var kept = names.Where(n => !Dropped.Contains(n) && n != OfflineAccess).Distinct(StringComparer.Ordinal).ToArray();
        return kept.Length == 0 ? null : string.Join(' ', kept);
    }

    /// <summary>
    /// The catalog's product permissions, in catalog order: no <c>*</c>, no built-in, no <c>keys:manage</c>. Catalog order is ordinal
    /// order (<c>PermissionCatalog.Permissions</c> is sorted with <see cref="StringComparer.Ordinal"/>), not the manifest's order.
    /// </summary>
    public static IReadOnlyList<string> ProductPermissions(Manifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        return manifest.Catalog.Permissions.Where(p => p != PermissionCatalog.All && !PermissionCatalog.IsBuiltIn(p)).ToList();
    }
}
