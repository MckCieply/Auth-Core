namespace Auth.Server.Tenancy;

/// <summary>
/// Who is doing something to a company: a member, with the role the database gave them a moment ago, or the operator
/// at the command line. Safety rule 1 (nobody grants more than they hold) binds a member and not the operator.
/// </summary>
public sealed class Actor
{
    private Actor(TenantContext? member) => Member = member;

    /// <summary>Whoever runs the instance: not a member of any company, and exempt from safety rule 1 (spec 0005 → Concepts).</summary>
    public static Actor Operator { get; } = new(null);

    public static Actor Of(TenantContext member)
    {
        ArgumentNullException.ThrowIfNull(member);

        return new Actor(member);
    }

    /// <summary>The acting member; <see langword="null"/> for the operator.</summary>
    public TenantContext? Member { get; }

    public bool IsOperator => Member is null;

    /// <summary>The member's user id; <see langword="null"/> for the operator.</summary>
    public Guid? UserId => Member?.UserId;

    /// <summary>
    /// Safety rule 1: whether this actor may give, create or edit a role that holds <paramref name="stored"/>. Every
    /// permission the role ends up with must be one the actor holds, and a role with <c>*</c> needs an actor whose own
    /// role holds <c>*</c>. A name that has left the catalog grants nothing today but is still stored and holds again when the name
    /// returns, so it counts too: the actor's own role must store it, or hold <c>*</c> (spec 0023 A12).
    /// </summary>
    public bool MayGrant(IEnumerable<string> stored, PermissionCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(catalog);

        if (Member is null)
        {
            return true;
        }

        var list = stored as IReadOnlyCollection<string> ?? [.. stored];
        if (list.Contains(PermissionCatalog.All, StringComparer.Ordinal))
        {
            return Member.HoldsAll;
        }

        return catalog.Expand(list).All(Member.Holds)
            && (Member.HoldsAll || list.Where(name => !catalog.Accepts(name)).All(name => Member.Stored.Contains(name, StringComparer.Ordinal)));
    }
}
