using Auth.Server.Agents;
using Auth.Server.Tenancy;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023 → Server metadata: the product permissions an agent may be granted (minor batch, Task 5).</summary>
public sealed class AgentScopesTests
{
    // PermissionCatalog keeps whatever the declared list holds, "*" included; the manifest parser refuses it, but ProductPermissions must not
    // depend on that: the all-permissions name is never a scope.
    [Fact]
    public void The_all_permissions_name_is_never_a_product_permission()
    {
        var manifest = new Manifest(["docs:read", PermissionCatalog.All], [new DefaultRole("admin", ["*"])]);

        Assert.Contains(PermissionCatalog.All, manifest.Catalog.Permissions);
        Assert.Equal(["docs:read"], AgentScopes.ProductPermissions(manifest));
    }

    [Fact]
    public void Built_in_permissions_are_never_product_permissions()
    {
        var manifest = new Manifest(["docs:read", PermissionCatalog.KeysManage], [new DefaultRole("admin", ["*"])]);

        Assert.Equal(["docs:read"], AgentScopes.ProductPermissions(manifest));
    }
}
