using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Auth.Server.ApiKeys;

/// <summary>What a verification reads of a key: never the label, never anything to write back.</summary>
public sealed record StoredKey(string Id, Guid CompanyId, string[] Permissions, byte[] SecretHash, DateTimeOffset ExpiresAt, DateTimeOffset? RevokedAt);

/// <summary>The one read of a verification: a key by its id. An interface so that the tests can count the reads (criteria 13 and 17).</summary>
public interface IApiKeyStore
{
    Task<StoredKey?> FindAsync(string id, CancellationToken cancellationToken);
}

public sealed class ApiKeyStore(AuthDbContext db) : IApiKeyStore
{
    public Task<StoredKey?> FindAsync(string id, CancellationToken cancellationToken) =>
        db.ApiKeys.AsNoTracking()
            .Where(k => k.Id == id)
            .Select(k => new StoredKey(k.Id, k.CompanyId, k.Permissions, k.SecretHash, k.ExpiresAt, k.RevokedAt))
            .SingleOrDefaultAsync(cancellationToken);
}
