using System.Globalization;
using Auth.Infrastructure.Persistence;
using Auth.Server.Audit;
using Auth.Server.Requests;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.Server.ApiKeys;

/// <summary>What <c>create-key</c> prints: the id, the whole key (this once) and the expiry.</summary>
public sealed record CreatedKey(string Id, string Key, DateTimeOffset ExpiresAt);

/// <summary>What <c>revoke-key</c> did: revoked now, or found already revoked.</summary>
public sealed record Revocation(string Id, bool AlreadyRevoked);

/// <summary>One line of <c>list-keys</c>.</summary>
public sealed record KeyListing(string Id, string Label, IReadOnlyList<string> Permissions, DateTimeOffset ExpiresAt, string State);

/// <summary>
/// The operator's key commands (spec 0020 → Operator CLI). The key is returned once by <see cref="CreateAsync"/> and is never logged or
/// written anywhere but the caller's output.
/// </summary>
public sealed class ApiKeyCommands(AuthDbContext db, ManifestHolder holder, AuditLog audit, TimeProvider clock)
{
    public const string Active = "active";
    public const string Expired = "expired";
    public const string Revoked = "revoked";

    public async Task<Outcome<CreatedKey>> CreateAsync(string org, string label, string permissions, string days, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(days);

        var manifest = holder.Current;
        if (!manifest.ApiKeys.Enabled)
        {
            return Outcome.Fail<CreatedKey>(ApiKeyErrors.ApiKeysDisabled);
        }

        if (await CompanyAsync(org, cancellationToken) is not { } company)
        {
            return Outcome.Fail<CreatedKey>(TenancyErrors.NotFound);
        }

        if (!NameInput.IsValid(label))
        {
            return Outcome.Fail<CreatedKey>(ApiKeyErrors.InvalidLabel);
        }

        if (ParsePermissions(permissions, manifest.Catalog) is not { } granted)
        {
            return Outcome.Fail<CreatedKey>(ApiKeyErrors.InvalidPermissions);
        }

        if (!int.TryParse(days, NumberStyles.None, CultureInfo.InvariantCulture, out var lifetime) || lifetime < 1 || lifetime > manifest.ApiKeys.MaxLifetimeDays)
        {
            return Outcome.Fail<CreatedKey>(ApiKeyErrors.InvalidLifetime);
        }

        // To the second, so that the printed expiry is the stored one.
        var now = clock.GetUtcNow();
        var createdAt = new DateTimeOffset(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
        var expiresAt = createdAt.AddDays(lifetime);
        var issued = ApiKeyFormat.NewKey();
        db.ApiKeys.Add(new ApiKey
        {
            Id = issued.Id,
            CompanyId = company.Id,
            Label = label,
            Permissions = granted,
            SecretHash = ApiKeyFormat.Hash(issued.Key),
            CreatedAt = createdAt,
            ExpiresAt = expiresAt,
        });
        audit.Stage(
            new AuditEntry
            {
                Kind = AuditKinds.ApiKeyCreated,
                OrgId = company.Id,
                OrgName = company.Name,
                Details = new Dictionary<string, object?>
                {
                    ["key_id"] = issued.Id,
                    ["label"] = label,
                    ["permissions"] = granted,
                    ["expires_at"] = ApiKeyFormat.Timestamp(expiresAt),
                },
            },
            Actor.Operator);
        await db.SaveChangesAsync(cancellationToken);   // the row and its audit row in one transaction
        return Outcome.Ok(new CreatedKey(issued.Id, issued.Key, expiresAt));
    }

    public async Task<Outcome<Revocation>> RevokeAsync(string keyId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keyId);

        // A whole key is not an id: it is refused like any unknown id and never echoed.
        if (keyId.Length != ApiKeyFormat.IdLength)
        {
            return Outcome.Fail<Revocation>(TenancyErrors.NotFound);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var key = await db.ApiKeys
            .FromSql($"""SELECT * FROM "ApiKeys" WHERE "Id" = {keyId} FOR UPDATE""")
            .SingleOrDefaultAsync(cancellationToken);
        if (key is null)
        {
            return Outcome.Fail<Revocation>(TenancyErrors.NotFound);
        }

        if (key.RevokedAt is not null)
        {
            return Outcome.Ok(new Revocation(key.Id, AlreadyRevoked: true));
        }

        key.RevokedAt = clock.GetUtcNow();
        var companyName = await db.Companies.AsNoTracking().Where(c => c.Id == key.CompanyId).Select(c => c.Name).SingleAsync(cancellationToken);
        audit.Stage(
            new AuditEntry
            {
                Kind = AuditKinds.ApiKeyRevoked,
                OrgId = key.CompanyId,
                OrgName = companyName,
                Details = new Dictionary<string, object?> { ["key_id"] = key.Id },
            },
            Actor.Operator);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Outcome.Ok(new Revocation(key.Id, AlreadyRevoked: false));
    }

    public async Task<Outcome<IReadOnlyList<KeyListing>>> ListAsync(string org, CancellationToken cancellationToken)
    {
        if (await CompanyAsync(org, cancellationToken) is not { } company)
        {
            return Outcome.Fail<IReadOnlyList<KeyListing>>(TenancyErrors.NotFound);
        }

        var now = clock.GetUtcNow();
        var rows = await db.ApiKeys.AsNoTracking()
            .Where(k => k.CompanyId == company.Id)
            .OrderByDescending(k => k.CreatedAt).ThenBy(k => k.Id)
            .Select(k => new { k.Id, k.Label, k.Permissions, k.ExpiresAt, k.RevokedAt })
            .ToListAsync(cancellationToken);
        return Outcome.Ok<IReadOnlyList<KeyListing>>(
        [
            .. rows.Select(k => new KeyListing(
                k.Id, k.Label, k.Permissions, k.ExpiresAt, k.RevokedAt is not null ? Revoked : k.ExpiresAt <= now ? Expired : Active)),
        ]);
    }

    /// <summary>An organization by its id as typed; a malformed id, an unknown one and a personal space are all not found.</summary>
    private async Task<Company?> CompanyAsync(string org, CancellationToken cancellationToken) =>
        IdInput.TryParse(org, out var id)
            ? await db.Companies.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id && c.Kind == CompanyKind.Organization, cancellationToken)
            : null;

    /// <summary>
    /// The list as typed, comma-separated: not empty, no empty item, no duplicate, each a permission the product declares. <c>*</c> and the
    /// built-ins are refused: they guard Auth-Core's own company API, which never accepts a key.
    /// </summary>
    private static string[]? ParsePermissions(string text, PermissionCatalog catalog)
    {
        if (text.Length == 0)
        {
            return null;
        }

        var items = text.Split(',');
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (item.Length == 0
                || !seen.Add(item)
                || item == PermissionCatalog.All
                || PermissionCatalog.BuiltIn.Contains(item, StringComparer.Ordinal)
                || !catalog.Accepts(item))
            {
                return null;
            }
        }

        return items;
    }
}
