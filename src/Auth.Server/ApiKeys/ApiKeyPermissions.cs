using Auth.Server.Tenancy;

namespace Auth.Server.ApiKeys;

/// <summary>
/// What a key may hold, for the operator's command and for <c>POST /auth/org/keys</c> alike (spec 0020, spec 0021): at least one name; no
/// empty name and no duplicate; each a permission the product declares, compared exactly. <c>*</c> and the five built-ins are refused: they
/// guard Auth-Core's own company API, which never accepts a key.
/// </summary>
internal static class ApiKeyPermissions
{
    public static bool Accepts(IReadOnlyList<string> items, PermissionCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(catalog);

        if (items.Count == 0)
        {
            return false;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (item.Length == 0 || !seen.Add(item) || item == PermissionCatalog.All || PermissionCatalog.IsBuiltIn(item) || !catalog.Accepts(item))
            {
                return false;
            }
        }

        return true;
    }
}
