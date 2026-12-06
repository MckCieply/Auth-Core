using Auth.Infrastructure.Persistence;
using Auth.Server.Account;
using Auth.Server.Audit;
using Auth.Server.Sessions;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.Server.ApiKeys;

/// <summary>
/// The company's keys as its key manager sees and changes them (spec 0021 → Company API). A key's rights never depend on who made it
/// (Decision 15); the maker is shown while they are a member.
/// </summary>
internal sealed class OrgKeyService(AuthDbContext db, CompanyGuard guard, ManifestHolder holder, TimeProvider clock, AuditLog audit)
{
    /// <summary>The most active keys a company may hold, whoever made them.</summary>
    public const int ActiveLimit = 100;

    /// <summary>How many revoked and expired keys the list shows, the newest.</summary>
    public const int NonActiveShown = 100;

    public async Task<OrgKeyList> ListAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var manifest = holder.Current;

        // One snapshot for all three reads: a key revoked between them cannot be listed twice or vanish.
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
        var active = await db.ApiKeys.AsNoTracking()
            .Where(k => k.CompanyId == companyId && k.RevokedAt == null && k.ExpiresAt > now)
            .ToListAsync(cancellationToken);
        var others = await db.ApiKeys.AsNoTracking()
            .Where(k => k.CompanyId == companyId && (k.RevokedAt != null || k.ExpiresAt <= now))
            .OrderByDescending(k => k.CreatedAt).ThenBy(k => EF.Functions.Collate(k.Id, "C"))
            .Take(NonActiveShown)
            .ToListAsync(cancellationToken);
        var keys = active.Concat(others)
            .OrderByDescending(k => k.CreatedAt).ThenBy(k => k.Id, StringComparer.Ordinal)
            .ToList();

        var makerIds = keys.Where(k => k.CreatedBy is not null).Select(k => k.CreatedBy!.Value).Distinct().ToList();
        var makers = await db.Memberships.AsNoTracking()
            .Where(m => m.CompanyId == companyId && makerIds.Contains(m.UserId))
            .Join(db.Users, m => m.UserId, u => u.Id, (m, u) => new { u.Id, u.Email })
            .ToDictionaryAsync(x => x.Id, x => x.Email!, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new OrgKeyList(
            [.. keys.Select(k => new OrgKeyItem(
                k.Id,
                k.Label,
                [.. k.Permissions.Where(manifest.Catalog.Accepts)],
                k.RevokedAt is not null ? ApiKeyCommands.Revoked : k.ExpiresAt <= now ? ApiKeyCommands.Expired : ApiKeyCommands.Active,
                ApiKeyFormat.Timestamp(k.CreatedAt),
                ApiKeyFormat.Timestamp(k.ExpiresAt),
                k.RevokedAt is { } revokedAt ? ApiKeyFormat.Timestamp(revokedAt) : null,
                k.CreatedVia,
                k.CreatedBy is { } maker && makers.TryGetValue(maker, out var email) ? new OrgKeyMaker(maker, email) : null))],
            manifest.ApiKeys.MaxLifetimeDays,
            ActiveLimit);
    }

    /// <summary>
    /// Under the company lock (spec 0021 → Creating a key): the caller still holds <c>keys:manage</c> (<c>permissions_changed</c>), the
    /// company still exists (<c>not_found</c>), the session of this device still exists and its window is still open (<c>session_required</c>,
    /// <c>confirmation_required</c>), the caller holds every permission asked for (<c>permission_not_held</c>), and the company has fewer than
    /// <see cref="ActiveLimit"/> active keys (<c>key_limit_reached</c>); then the row and <c>api_key.created</c> in one transaction. A refusal
    /// writes nothing.
    /// </summary>
    public async Task<Outcome<OrgKeyCreated>> CreateAsync(
        SettingsCaller caller, string label, IReadOnlyList<string> permissions, int lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(permissions);

        var companyId = caller.Tenant.CompanyId;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var entered = await guard.EnterAsync(Actor.Of(caller.Tenant), companyId, PermissionCatalog.KeysManage, cancellationToken);
        if (!entered.Succeeded)
        {
            return Outcome.Fail<OrgKeyCreated>(entered.Error!);
        }

        var member = entered.Value!.Member!;
        var clockNow = clock.GetUtcNow();   // one instant for the window, the bound and the key
        var now = clockNow.AddTicks(-(clockNow.Ticks % TimeSpan.TicksPerMicrosecond));
        var session = await DeviceSessions.ReadAsync(db, caller.Session.TokenId, caller.UserId, now, cancellationToken, caller.Session.Company);
        if (session is null || !SettingsCallers.IsOfSession(member, caller.Session.Company))
        {
            return Outcome.Fail<OrgKeyCreated>(TenancyErrors.SessionRequired);
        }

        if (!session.IsConfirmedAt(now))
        {
            return Outcome.Fail<OrgKeyCreated>(TenancyErrors.ConfirmationRequired);
        }

        if (!permissions.All(member.Holds))
        {
            return Outcome.Fail<OrgKeyCreated>(TenancyErrors.PermissionNotHeld);
        }

        if (await db.ApiKeys.CountAsync(k => k.CompanyId == companyId && k.RevokedAt == null && k.ExpiresAt > clockNow, cancellationToken) >= ActiveLimit)
        {
            return Outcome.Fail<OrgKeyCreated>(ApiKeyErrors.KeyLimitReached);
        }

        // To the second, so that the answered expiry is the stored one (as create-key).
        var createdAt = new DateTimeOffset(clockNow.Ticks - (clockNow.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
        var expiresAt = createdAt.AddDays(lifetime);
        string[] granted = [.. permissions];
        var issued = ApiKeyFormat.NewKey();
        db.ApiKeys.Add(new ApiKey
        {
            Id = issued.Id,
            CompanyId = companyId,
            Label = label,
            Permissions = granted,
            SecretHash = ApiKeyFormat.Hash(issued.Key),
            CreatedAt = createdAt,
            ExpiresAt = expiresAt,
            CreatedBy = member.UserId,
            CreatedVia = ApiKey.ViaApi,
        });
        audit.Stage(
            new AuditEntry
            {
                Kind = AuditKinds.ApiKeyCreated,
                OrgId = companyId,
                OrgName = member.CompanyName,
                Details = new Dictionary<string, object?>
                {
                    ["key_id"] = issued.Id,
                    ["label"] = label,
                    ["permissions"] = granted,
                    ["expires_at"] = ApiKeyFormat.Timestamp(expiresAt),
                    ["via"] = ApiKey.ViaApi,
                },
            },
            Actor.Of(member));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Outcome.Ok(new OrgKeyCreated(issued.Id, issued.Key, label, granted, ApiKeyFormat.Timestamp(createdAt), ApiKeyFormat.Timestamp(expiresAt)));
    }

    /// <summary>
    /// Under the company lock (spec 0021 → <c>DELETE /auth/org/keys/{id}</c>): the caller still holds <c>keys:manage</c>
    /// (<c>permissions_changed</c>) and the company still exists (<c>not_found</c>); the key by its id and this company, locked for update
    /// (none: <c>not_found</c>). A revoked key writes nothing; otherwise <c>RevokedAt</c> and <c>api_key.revoked</c> commit together. Any
    /// key of the company, whoever made it and whatever it holds (Decision 6).
    /// </summary>
    public async Task<Outcome> RevokeAsync(TenantContext caller, string keyId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(keyId);

        var companyId = caller.CompanyId;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var entered = await guard.EnterAsync(Actor.Of(caller), companyId, PermissionCatalog.KeysManage, cancellationToken);
        if (!entered.Succeeded)
        {
            return entered.Without;
        }

        var member = entered.Value!.Member!;
        var key = await db.ApiKeys
            .FromSql($"""SELECT * FROM "ApiKeys" WHERE "Id" = {keyId} AND "CompanyId" = {companyId} FOR UPDATE""")
            .SingleOrDefaultAsync(cancellationToken);
        if (key is null)
        {
            return Outcome.Fail(TenancyErrors.NotFound);
        }

        if (key.RevokedAt is not null)
        {
            return Outcome.Done;   // as revoke-key: nothing written for a revoked key
        }

        key.RevokedAt = clock.GetUtcNow();
        audit.Stage(
            new AuditEntry
            {
                Kind = AuditKinds.ApiKeyRevoked,
                OrgId = companyId,
                OrgName = member.CompanyName,
                Details = new Dictionary<string, object?> { ["key_id"] = key.Id, ["via"] = ApiKey.ViaApi },
            },
            Actor.Of(member));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Outcome.Done;
    }
}
