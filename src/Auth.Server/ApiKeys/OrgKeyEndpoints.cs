using Auth.Infrastructure.Persistence;
using Auth.Server.Account;
using Auth.Server.Api;
using Auth.Server.Email;
using Auth.Server.Requests;
using Auth.Server.Tenancy;
using OpenIddict.Abstractions;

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

        keys.MapPost("keys", CreateAsync)
            .WithDescription("Creates an API key of the company and answers it whole, this once. Needs the confirmation window of this "
                + "device's session (`POST /auth/account/confirm`). A key holds only product permissions, each one the caller holds. "
                + ActsOnTokenCompany)
            .ReadsJson<OrgKeyRequest>()
            .ReadsRefreshCookie(SettingsRoutes.RefreshCookieRead)
            .Produces<OrgKeyCreated>(StatusCodes.Status201Created)
            .ProducesError(
                StatusCodes.Status400BadRequest,
                TenancyErrors.InvalidRequest, ApiKeyErrors.InvalidLabel, ApiKeyErrors.InvalidPermissions, ApiKeyErrors.InvalidLifetime)
            .ProducesError(StatusCodes.Status401Unauthorized, TenancyErrors.SessionRequired)
            .ProducesError(StatusCodes.Status403Forbidden, TenancyErrors.ConfirmationRequired, TenancyErrors.PermissionNotHeld)
            .ProducesError(StatusCodes.Status404NotFound, TenancyErrors.NotFound)
            .ProducesError(StatusCodes.Status409Conflict, ApiKeyErrors.KeyLimitReached)
            .ProducesGuarded();

        keys.MapDelete("keys/{id}", RevokeAsync)
            .WithDescription("Revokes an API key of the company, whoever made it; a revoked key answers `204` again and nothing is written. "
                + "A backend refuses the key within 30 seconds. " + ActsOnTokenCompany)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesError(StatusCodes.Status404NotFound, TenancyErrors.NotFound)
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

    public static async Task<IResult> CreateAsync(
        HttpContext http, MembershipReader memberships, AuthDbContext db, IOpenIddictTokenManager tokens, ManifestHolder holder,
        OrgKeyService keys, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(memberships);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(holder);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(clock);

        var access = await CompanyAccess.AuthorizeAsync(http, memberships, PermissionCatalog.KeysManage);
        if (access.Caller is null)
        {
            return access.Failure!;
        }

        if (await OrgKeyBodyReader.ReadAsync(http.Request, http.RequestAborted) is not { } body)
        {
            return ApiResults.InvalidRequest();
        }

        var manifest = holder.Current;
        if (!NameInput.IsValid(body.Label))
        {
            return ApiResults.Error(ApiKeyErrors.InvalidLabel);
        }

        if (!ApiKeyPermissions.Accepts(body.Permissions, manifest.Catalog))
        {
            return ApiResults.Error(ApiKeyErrors.InvalidPermissions);
        }

        if (!ApiKeyLifetime.TryParse(body.Days, manifest.ApiKeys.MaxLifetimeDays, out var lifetime))
        {
            return ApiResults.Error(ApiKeyErrors.InvalidLifetime);
        }

        // Spec 0012's window, of the session of this device (its refresh cookie). A membership gone since the check above is the token no
        // longer matching the database.
        var read = await SettingsCallers.ReadAsync(http, db, tokens, memberships, clock, http.RequestAborted);
        if (read.Caller is not { } caller)
        {
            return read.Code == TenancyErrors.NoMembership ? ApiResults.Error(TenancyErrors.PermissionsChanged) : read.Refusal!;
        }

        if (!caller.Session.IsConfirmedAt(StorableTime.Now(clock)))
        {
            return ApiResults.Error(TenancyErrors.ConfirmationRequired);
        }

        var created = await keys.CreateAsync(caller, body.Label, body.Permissions, lifetime, http.RequestAborted);
        return created.Succeeded ? ApiResults.Created(created.Value!) : ApiResults.Refused(created.Without);
    }

    /// <summary>
    /// The revocation. An id that is not a key id (<see cref="ApiKeyFormat.IsId"/>; a whole key pasted in included) is
    /// <c>404</c> before any read, and is never echoed or logged by this code.
    /// </summary>
    public static async Task<IResult> RevokeAsync(string id, HttpContext http, MembershipReader memberships, OrgKeyService keys)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(memberships);
        ArgumentNullException.ThrowIfNull(keys);

        var access = await CompanyAccess.AuthorizeAsync(http, memberships, PermissionCatalog.KeysManage);
        if (access.Caller is not { } caller)
        {
            return access.Failure!;
        }

        if (!ApiKeyFormat.IsId(id))
        {
            return ApiResults.NotFound();
        }

        var revoked = await keys.RevokeAsync(caller, id, http.RequestAborted);
        return revoked.Succeeded ? ApiResults.NoContent() : ApiResults.Refused(revoked);
    }
}
