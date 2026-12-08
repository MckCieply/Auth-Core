using Auth.Infrastructure.Persistence;
using Auth.Server.Audit;
using Microsoft.EntityFrameworkCore;

namespace Auth.Server.Tenancy;

/// <summary>What a removal did to the account: <paramref name="AccountDeleted"/> when the removed company was its last space, so the account went with it.</summary>
public sealed record MemberRemoval(bool AccountDeleted);

/// <summary>
/// Lists the members of a company, changes their roles and removes them (spec 0005 → Company API, Safety rules, Effects).
/// The company API and the operator command both call it. Everything that changes anything runs in one transaction
/// that begins by locking the company, so that the last-manager check and the change cannot be interleaved with another.
/// </summary>
public sealed class MemberService(
    AuthDbContext db, CompanyGuard guard, ManifestHolder manifest, AccountDeletion deletion, AuditLog audit, Auth.Server.Agents.AgentGrantRevoker revoker)
{
    /// <summary>The company's members, sorted by address, ordinally.</summary>
    public async Task<IReadOnlyList<MemberItem>> ListAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var rows = await (
            from membership in db.Memberships.AsNoTracking()
            join user in db.Users.AsNoTracking() on membership.UserId equals user.Id
            join role in db.CompanyRoles.AsNoTracking() on membership.RoleId equals role.Id
            where membership.CompanyId == companyId
            select new { membership.UserId, user.Email, RoleId = role.Id, RoleName = role.Name, membership.JoinedAt })
            .ToListAsync(cancellationToken);

        return [.. rows
            .OrderBy(r => r.Email, StringComparer.Ordinal)
            .Select(r => new MemberItem(r.UserId, r.Email ?? "", new RoleRef(r.RoleId, r.RoleName), r.JoinedAt.UtcDateTime))];
    }

    /// <summary>
    /// Gives a member another role of the company. Refused: the member or the role is not in the company (<c>not_found</c>);
    /// the actor is the member (<c>cannot_change_self</c>, rule 3); the new role, or the member's current one, holds what the actor does not (rule 1); the change
    /// would leave the company without a manager (<c>last_manager</c>, rule 2). Ends no session: the member's next refresh
    /// carries the change.
    /// </summary>
    public async Task<Outcome> ChangeRoleAsync(Actor actor, Guid companyId, Guid userId, Guid roleId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var entered = await guard.EnterAsync(actor, companyId, PermissionCatalog.MembersManage, cancellationToken);
        if (!entered.Succeeded)
        {
            return entered.Without;
        }

        var current = entered.Value!;
        var membership = await db.Memberships.FirstOrDefaultAsync(m => m.CompanyId == companyId && m.UserId == userId, cancellationToken);
        var role = await db.CompanyRoles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == roleId && r.CompanyId == companyId, cancellationToken);
        if (membership is null || role is null)
        {
            return Outcome.Fail(TenancyErrors.NotFound);
        }

        if (current.UserId == userId)
        {
            return Outcome.Fail(TenancyErrors.CannotChangeSelf);
        }

        // Rule 1, both ways: the role the member would get, and the role they have now.
        var catalog = manifest.Current.Catalog;
        if (!current.MayGrant(role.Permissions, catalog) || !await MayTouchAsync(current, membership, cancellationToken))
        {
            return Outcome.Fail(TenancyErrors.PermissionNotHeld);
        }

        var people = await CompanyPeople.LoadAsync(db, companyId, catalog, cancellationToken);
        if (CompanyPeople.LeavesNone(people.Managers(), people.ManagersIfMemberHad(userId, roleId)))
        {
            return Outcome.Fail(TenancyErrors.LastManager);
        }

        var previousRole = await db.CompanyRoles.AsNoTracking().Where(r => r.Id == membership.RoleId).Select(r => r.Name).SingleAsync(cancellationToken);
        membership.RoleId = roleId;
        audit.Stage(
            new AuditEntry
            {
                Kind = AuditKinds.MemberRoleChanged,
                SubjectUserId = userId,
                SubjectEmail = await EmailOfAsync(userId, cancellationToken),
                OrgId = companyId,
                OrgName = await audit.CompanyNameAsync(companyId, cancellationToken),
                TargetId = roleId,
                Details = new Dictionary<string, object?> { ["from"] = previousRole, ["to"] = role.Name },
            },
            current);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Outcome.Done;
    }

    /// <summary>
    /// Removes a member: the membership in this company goes, and every refresh token of the session in it is refused. When that was the
    /// account's last space the account is deleted with it (spec 0010), its sessions and links included: a login is the <c>401</c> of an
    /// unknown address, and a later invitation makes a new account. An account that belongs to another space is kept, with its membership
    /// and sessions there (spec 0015); the result says which it was. Refused: not a member (<c>not_found</c>); the actor is the member
    /// (<c>cannot_change_self</c>); the member's role holds what the actor does not (<c>permission_not_held</c>, rule 1); the removal would leave the company without a manager (<c>last_manager</c>), unless
    /// <paramref name="force"/> — which only the operator has.
    /// </summary>
    public async Task<Outcome<MemberRemoval>> RemoveAsync(Actor actor, Guid companyId, Guid userId, bool force, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var entered = await guard.EnterAsync(actor, companyId, PermissionCatalog.MembersManage, cancellationToken);
        if (!entered.Succeeded)
        {
            return new Outcome<MemberRemoval>(null, entered.Error, entered.RetryAfter);
        }

        var current = entered.Value!;
        var membership = await db.Memberships.AsNoTracking()
            .FirstOrDefaultAsync(m => m.CompanyId == companyId && m.UserId == userId, cancellationToken);
        if (membership is null)
        {
            return Outcome.Fail<MemberRemoval>(TenancyErrors.NotFound);
        }

        if (current.UserId == userId)
        {
            return Outcome.Fail<MemberRemoval>(TenancyErrors.CannotChangeSelf);
        }

        // Rule 1 reaches the member's current role: nobody pushes out a member who holds more than they do.
        if (!await MayTouchAsync(current, membership, cancellationToken))
        {
            return Outcome.Fail<MemberRemoval>(TenancyErrors.PermissionNotHeld);
        }

        if (!force)
        {
            var people = await CompanyPeople.LoadAsync(db, companyId, manifest.Current.Catalog, cancellationToken);
            if (CompanyPeople.LeavesNone(people.Managers(), people.ManagersWithout(userId)))
            {
                return Outcome.Fail<MemberRemoval>(TenancyErrors.LastManager);
            }
        }

        var removedRole = await db.CompanyRoles.AsNoTracking().Where(r => r.Id == membership.RoleId).Select(r => r.Name).SingleAsync(cancellationToken);
        var details = new Dictionary<string, object?> { ["role"] = removedRole };
        if (force)
        {
            details["forced"] = true;
        }

        // Read before the deletion: the address goes with the account.
        audit.Stage(
            new AuditEntry
            {
                Kind = AuditKinds.MemberRemoved,
                SubjectUserId = userId,
                SubjectEmail = await EmailOfAsync(userId, cancellationToken),
                OrgId = companyId,
                OrgName = await audit.CompanyNameAsync(companyId, cancellationToken),
                Details = details,
            },
            current);

        // The membership goes first, by a direct delete in this transaction (its row lock is the first lock on the member's rows).
        await db.Memberships.Where(m => m.CompanyId == companyId && m.UserId == userId).ExecuteDeleteAsync(cancellationToken);

        // Another space left: the account is kept, with its other sessions. A plain read, no account row lock (spec 0017 → Locks): the
        // routine locks the account itself, and only for an account that has none left.
        var deleted = false;
        if (!await db.Memberships.AsNoTracking().AnyAsync(m => m.UserId == userId, cancellationToken))
        {
            // The account lost its last space, so it is deleted (spec 0010): its sessions and links go with it, and its own row is staged
            // and names this company. Under the company lock only: no address lock (spec 0010 → Locks).
            // The routine counts again under the account row and keeps an account that gained a membership meanwhile: its answer is the truth.
            deleted = await deletion.DeleteAsync(userId, AccountDeletionReason.MemberRemoved, current, companyId, cancellationToken) > 0;
        }

        // Spec 0023 → Lock order: the agent grants end after the membership delete (a refresh holds the membership, then the grant row) and
        // after the account step (a password reset holds the account row, then the tokens, then the authorizations). An account deleted
        // above took its grants with it by cascade; account.deleted is the record of that.
        await revoker.RevokeInCompanyAsync(companyId, userId, current.UserId, cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Outcome.Ok(new MemberRemoval(deleted));
    }

    private Task<string?> EmailOfAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Email).FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Safety rule 1, the other way round: whether the actor may remove this member or change their role. Not when the
    /// member's current role holds a permission the actor lacks, and a role with <c>*</c> only by an actor whose own role
    /// holds <c>*</c>. The operator may always.
    /// </summary>
    private async Task<bool> MayTouchAsync(Actor actor, Membership membership, CancellationToken cancellationToken)
    {
        var held = await db.CompanyRoles.AsNoTracking()
            .Where(r => r.Id == membership.RoleId)
            .Select(r => r.Permissions)
            .SingleAsync(cancellationToken);
        return actor.MayGrant(held, manifest.Current.Catalog);
    }
}
