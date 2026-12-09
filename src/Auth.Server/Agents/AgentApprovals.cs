using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023, Decision 17 (ruling T14-pw): an approval is made by one session of one password. When a session of the person ends (a
/// logout, a password change or reset, an unlink) the person's approved requests whose ticket is not used yet become denials, so the
/// ticket's use ends in <c>access_denied</c> and no grant outlives the change. Fail closed: a logout of another tab denies them too, and
/// the person approves again (the window is the ticket's 2 minutes). The row is changed in the caller's transaction.
/// </summary>
public static class AgentApprovals
{
    public static Task<int> DenyUnusedAsync(AuthDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        return db.PendingAgentRequests
            .Where(r => r.UserId == userId && r.Decision == PendingAgentRequest.Approved && r.ConsumedAt == null)
            .ExecuteUpdateAsync(
                s => s.SetProperty(r => r.Decision, PendingAgentRequest.Denied)
                    .SetProperty(r => r.CompanyId, (Guid?)null)
                    .SetProperty(r => r.ApprovedPermissions, (string[]?)null),
                cancellationToken);
    }
}
