namespace Auth.Server.ApiKeys;

/// <summary>Who made a key through the API, while they are a member of the company (spec 0021).</summary>
public sealed record OrgKeyMaker(Guid UserId, string Email);

/// <summary>
/// One key of <c>GET /auth/org/keys</c>: never the key, its secret part or its hash. <paramref name="Permissions"/> holds only names the
/// catalog still has; <paramref name="State"/> is <c>active</c>, <c>expired</c> or <c>revoked</c>, as <c>list-keys</c> says it.
/// </summary>
public sealed record OrgKeyItem(
    string Id, string Label, IReadOnlyList<string> Permissions, string State, string CreatedAt, string ExpiresAt, string? RevokedAt,
    string CreatedVia, OrgKeyMaker? CreatedBy);

/// <summary>The keys of the company: every active key and the newest 100 others, newest first; the longest lifetime and the bound.</summary>
public sealed record OrgKeyList(IReadOnlyList<OrgKeyItem> Keys, int MaxLifetimeDays, int ActiveLimit);

/// <summary>The body of <c>POST /auth/org/keys</c>, for the document; the endpoint reads the body member by member.</summary>
public sealed record OrgKeyRequest(string Label, IReadOnlyList<string> Permissions, int Days);

/// <summary>The answer of <c>POST /auth/org/keys</c>: the whole key, this once.</summary>
public sealed record OrgKeyCreated(string Id, string Key, string Label, IReadOnlyList<string> Permissions, string CreatedAt, string ExpiresAt)
{
    /// <summary>The whole key never reaches a log or a failed assertion through the generated text.</summary>
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Id = ").Append(Id);
        return true;
    }
}
