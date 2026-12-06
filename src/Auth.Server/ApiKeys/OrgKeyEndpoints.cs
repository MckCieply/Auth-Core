using Auth.Server.Api;
using Auth.Server.Tenancy;

namespace Auth.Server.ApiKeys;

/// <summary>
/// <c>/auth/org/keys</c> (spec 0021 → Company API): the company's key manager lists, creates and revokes its keys. Mapped only while API
/// keys are on; off, the paths answer as any unknown path. Every call is checked against the database (<c>keys:manage</c>), never the token.
/// </summary>
internal static class OrgKeyEndpoints
{
    public const string KeysPath = "/auth/org/keys";

    private const string ActsOnTokenCompany =
        "Acts on the company of the token (its `org_id`). Needs `keys:manage`, read from the database.";

    public static IEndpointRouteBuilder MapOrgKeyApi(this IEndpointRouteBuilder app)
    {
        var keys = app.MapGroup(OrgEndpoints.OrgPath).RequireAuthorization().WithTags("API keys");

        keys.MapGet("keys", ListAsync)
            .WithDescription("The company's API keys: every active key and the newest 100 others, newest first, never the key itself. "
                + ActsOnTokenCompany)
            .Produces<OrgKeyList>()
            .ProducesGuarded();

        return app;
    }

    public static async Task<IResult> ListAsync(HttpContext http, MembershipReader memberships, OrgKeyService keys)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(memberships);
        ArgumentNullException.ThrowIfNull(keys);

        var access = await CompanyAccess.AuthorizeAsync(http, memberships, PermissionCatalog.KeysManage);
        return access.Caller is { } caller
            ? ApiResults.Ok(await keys.ListAsync(caller.CompanyId, http.RequestAborted))
            : access.Failure!;
    }
}
