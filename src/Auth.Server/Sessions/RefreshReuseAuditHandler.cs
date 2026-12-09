using Auth.Infrastructure.Persistence;
using Auth.Server.Agents;
using Auth.Server.Audit;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Auth.Server.Sessions;

/// <summary>
/// Records <c>refresh.reuse_detected</c> (spec 0008 → Audit log). OpenIddict decides a reuse in <c>ValidateTokenEntry</c>, where a
/// rejection ends the handlers after it, so this handler runs just before and asks the same question: the entry is a refresh
/// token, it has been redeemed, and the redemption is older than the reuse leeway. Inside the leeway an honest retry is let
/// through and nothing is recorded; once OpenIddict has revoked the family the status is <c>revoked</c>, so a repeated replay does
/// not record again. The row names the session's company (spec 0015): the one the reused token carries (<see cref="SessionCompany"/>, read
/// from <c>context.Principal</c>, which earlier handlers have already set at this handler's order), with its name read now; for a token of the
/// code before this version, which carries none, or not both claims readable, the space a sign-in would take. It changes nothing about the answer: once the token entry has been read, a failure to
/// look up the company or to write the row is logged at <c>Warning</c> and swallowed, so that OpenIddict still decides the reuse and revokes
/// the family.
/// For the token of an agent's grant it also ends the grant (spec 0023, reason <c>ended</c>, one audit row) and revokes the grant's
/// authorization, so the replay leaves no live grant behind; a failure to record the end is a <c>Warning</c> (the authorization revoke still
/// runs), a failure to revoke the authorization an <c>Error</c>.
/// </summary>
public sealed partial class RefreshReuseAuditHandler(
    IOpenIddictTokenManager tokens, IOpenIddictAuthorizationManager authorizations, AgentGrantRevoker revoker, TimeProvider clock, AuditLog audit, AuthDbContext db, MembershipReader memberships,
    ILogger<RefreshReuseAuditHandler> logger)
    : IOpenIddictServerHandler<OpenIddictServerEvents.ValidateTokenContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ValidateTokenContext>()
            .UseScopedHandler<RefreshReuseAuditHandler>()
            .SetOrder(OpenIddictServerHandlers.Protection.ValidateTokenEntry.Descriptor.Order - 1)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    /// <inheritdoc />
    public async ValueTask HandleAsync(OpenIddictServerEvents.ValidateTokenContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (string.IsNullOrEmpty(context.TokenId))
        {
            return;
        }

        var token = await tokens.FindByIdAsync(context.TokenId, context.CancellationToken);
        if (token is not null
            && await tokens.HasTypeAsync(token, TokenTypeIdentifiers.Private.AuthorizationCode, context.CancellationToken)
            && await tokens.HasStatusAsync(token, Statuses.Redeemed, context.CancellationToken))
        {
            // A replayed code: OpenIddict revokes the tokens of its chain. An agent's authorization is permanent, which OpenIddict keeps,
            // so the grant would stay live (spec 0023 -> Connected agents); this ends it, with the reason ended and one
            // agent.grant_revoked row, as the lock-race replay does (Ruling T15-replay-audit).
            await EndAgentAuthorizationAsync(token, recordEnded: true, context.CancellationToken);
            return;
        }

        if (token is null
            || !await tokens.HasTypeAsync(token, TokenTypeIdentifiers.RefreshToken, context.CancellationToken)
            || !await tokens.HasStatusAsync(token, Statuses.Redeemed, context.CancellationToken)
            || await tokens.GetRedemptionDateAsync(token, context.CancellationToken) is not { } redeemedAt
            || redeemedAt + SessionPolicy.ReuseLeeway > clock.GetUtcNow())
        {
            return;
        }

        await EndAgentAuthorizationAsync(token, recordEnded: false, context.CancellationToken);

        try
        {
            var subject = Guid.TryParse(await tokens.GetSubjectAsync(token, context.CancellationToken), out var userId) ? userId : (Guid?)null;
            Guid? companyId;
            string? companyName;
            IReadOnlyDictionary<string, object?>? details = null;
            if (context.Principal is { } agent && Guid.TryParse(agent.GetClaim(Agents.AgentClaims.GrantId), out var grantId))
            {
                // Spec 0023: an agent's grant names its company; the person's sign-in space is not the agent's.
                var grant = await db.AgentGrants.AsNoTracking().Where(g => g.Id == grantId)
                    .Select(g => new { g.CompanyId, Name = db.Companies.Where(c => c.Id == g.CompanyId).Select(c => c.Name).FirstOrDefault() })
                    .FirstOrDefaultAsync(context.CancellationToken);
                companyId = grant?.CompanyId;
                companyName = grant?.Name;
                details = new Dictionary<string, object?> { ["grant_id"] = grantId, ["client_id"] = agent.GetClaim(Agents.AgentClaims.ClientId) };
            }
            else if (context.Principal is { } principal && SessionCompany.Read(principal) is { } session)
            {
                // The company the session signed in to, read now: its name is null once the company is gone.
                companyId = session.CompanyId;
                companyName = await db.Companies
                    .Where(c => c.Id == session.CompanyId)
                    .Select(c => c.Name)
                    .FirstOrDefaultAsync(context.CancellationToken);
            }
            else
            {
                // A token of the code before spec 0015 names no company: the space a sign-in would take.
                var tenant = subject is { } id ? await memberships.ReadSignInSpaceAsync(id, context.CancellationToken) : null;
                companyId = tenant?.CompanyId;
                companyName = tenant?.CompanyName;
            }

            await audit.WriteAloneAsync(new AuditEntry
            {
                Kind = AuditKinds.RefreshReuseDetected,
                SubjectUserId = subject,
                OrgId = companyId,
                OrgName = companyName,
                Details = details,
            });
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !context.CancellationToken.IsCancellationRequested)
        {
            // No row: a handler that throws here would stop ValidateTokenEntry, and the replay would get a 500 and keep its family.
            LogNotRecorded(logger, exception);
        }
    }

    /// <summary>
    /// Revokes the authorization of an agent's grant (its row in <c>AgentGrants</c> names it); a person's session authorization is ad hoc
    /// and OpenIddict revokes it itself. A failure is logged and swallowed, as for the audit row.
    /// </summary>
    private async ValueTask EndAgentAuthorizationAsync(object token, bool recordEnded, CancellationToken cancellationToken)
    {
        try
        {
            if (await tokens.GetAuthorizationIdAsync(token, cancellationToken) is not { } authorizationId
                || await db.AgentGrants.AsNoTracking().Where(g => g.AuthorizationId == authorizationId).Select(g => (Guid?)g.Id)
                    .FirstOrDefaultAsync(cancellationToken) is not { } grantId
                || await authorizations.FindByIdAsync(authorizationId, cancellationToken) is not { } authorization)
            {
                return;
            }

            if (recordEnded)
            {
                try
                {
                    // The revoker's conditional update (RevokedAt is null) makes this a no-op after the race path or the pruner ended the
                    // grant, so one grant never gets two rows.
                    await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                    await revoker.RevokeAsync(grantId, AgentGrant.ReasonEnded, null, audited: true, cancellationToken);
                    await db.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    LogEndNotRecorded(logger, exception);   // the bare authorization revoke below is the fallback
                }
            }

            await authorizations.TryRevokeAsync(authorization, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogNotEnded(logger, exception);
        }
    }

    // Error: the replayed grant's authorization stays valid, which the person's connected-agents list then shows as a live grant.
    [LoggerMessage(Level = LogLevel.Error, Message = "The authorization of an agent's grant could not be revoked after a replayed token; OpenIddict still revokes the tokens.")]
    private static partial void LogNotEnded(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The end of an agent's grant could not be recorded after a replayed token; the authorization is still revoked.")]
    private static partial void LogEndNotRecorded(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A reused refresh token could not be recorded in the audit log; the refresh is answered as usual.")]
    private static partial void LogNotRecorded(ILogger logger, Exception exception);
}
