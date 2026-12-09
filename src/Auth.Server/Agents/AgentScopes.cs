using Auth.Server.Tenancy;

namespace Auth.Server.Agents;

/// <summary>Spec 0023 → Server metadata and Authorization endpoint: what an agent may be granted.</summary>
public static class AgentScopes
{
    public const string OfflineAccess = "offline_access";

    /// <summary>The OpenID Connect names an agent may send; dropped, never granted, shown or echoed.</summary>
    public static readonly IReadOnlySet<string> Dropped = new HashSet<string>(StringComparer.Ordinal) { "openid", "profile", "email", "address", "phone" };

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
