using Auth.Infrastructure.Persistence;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.Server.ApiKeys;

/// <summary>
/// The company's keys as its key manager sees and changes them (spec 0021 → Company API). A key's rights never depend on who made it
/// (Decision 15); the maker is shown while they are a member.
/// </summary>
internal sealed class OrgKeyService(AuthDbContext db, ManifestHolder holder, TimeProvider clock)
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
}
