using System.Security.Claims;
using Auth.Infrastructure.Persistence;
using Auth.Server.Email;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Token endpoint: one transaction for the grant check, the grant's writes and OpenIddict's saves, built like
/// AtomicSignInResult. The answer's body is held until the commit. A final cause revokes the grant and commits that alone.
/// </summary>
public sealed class AgentSignInResult(ClaimsPrincipal tokenPrincipal, Guid grantId, bool firstRedemption, IReadOnlyList<string>? narrowedTo) : IResult
{
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var services = httpContext.RequestServices;
        var db = services.GetRequiredService<AuthDbContext>();
        var check = services.GetRequiredService<AgentGrantCheck>();
        var revoker = services.GetRequiredService<AgentGrantRevoker>();
        var clock = services.GetRequiredService<TimeProvider>();
        var cancellationToken = httpContext.RequestAborted;
        var realBody = httpContext.Response.Body;
        await using var held = new MemoryStream();
        GrantCheck verdict;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            verdict = await check.RunAsync(grantId, tokenPrincipal.GetAuthorizationId(), firstRedemption, cancellationToken);
            if (!verdict.Passed)
            {
                if (verdict is { FinalReason: { } reason, Grant: { } ended })
                {
                    await revoker.RevokeAsync(ended.Id, reason, null, audited: true, cancellationToken);
                    await db.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                }

                await AgentTokenEndpoint.InvalidGrant("The grant is no longer valid.").ExecuteAsync(httpContext);
                return;
            }

            // The set the person approved: the authorization's scopes. A row from before A11 has none; it falls back to the grant's
            // current set, which then is the best that is known.
            var authorizationId = tokenPrincipal.GetAuthorizationId()!;
            var authorizationRow = await services.GetRequiredService<IOpenIddictAuthorizationManager>().FindByIdAsync(authorizationId, cancellationToken);
            var approved = authorizationRow is null ? System.Collections.Immutable.ImmutableArray<string>.Empty : await services.GetRequiredService<IOpenIddictAuthorizationManager>().GetScopesAsync(authorizationRow, cancellationToken);
            IReadOnlyList<string> approvedSet = approved.Length == 0 ? verdict.Grant!.Permissions : [.. approved];
            if (narrowedTo is not null && narrowedTo.Except(approvedSet, StringComparer.Ordinal).Any())
            {
                // Beyond what the person consented to: nothing is written, the transaction rolls back.
                await AgentTokenEndpoint.Refuse(OpenIddictConstants.Errors.InvalidScope, "A refresh can only narrow the grant's scope.").ExecuteAsync(httpContext);
                return;
            }

            var grant = verdict.Grant!;
            var now = StorableTime.Now(clock);
            if (firstRedemption)
            {
                await revoker.ReplaceOlderAsync(grant, cancellationToken);
                grant.FirstUsedAt = now;
                verdict.Client!.RegisteredFrom = null;
            }

            grant.LastUsedAt = now;
            grant.RefreshExpiresAt = now + AgentGrantDefaults.RefreshSlide;
            await db.SaveChangesAsync(cancellationToken);

            var permissions = narrowedTo is null ? verdict.Permissions : [.. verdict.Permissions.Intersect(narrowedTo, StringComparer.Ordinal)];
            var principal = AgentPrincipal.Create(new AgentPrincipalValues(
                grant.UserId, grant.CompanyId, verdict.Tenant!.Kind, permissions, verdict.Client!.ClientId, grant.Id, grant.Resource,
                grant.AuthorizationId, approvedSet));
            var remaining = grant.ExpiresAt - now;
            principal.SetRefreshTokenLifetime(remaining < AgentGrantDefaults.RefreshSlide ? remaining : AgentGrantDefaults.RefreshSlide);

            httpContext.Response.Body = held;
            try
            {
                await Results.SignIn(principal, null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme).ExecuteAsync(httpContext);
                if (httpContext.Response.StatusCode != StatusCodes.Status200OK)
                {
                    throw new InvalidOperationException("OpenIddict refused an agent's sign-in after the grant check; nothing is committed.");
                }

                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch
            {
                httpContext.Response.Body = realBody;
                httpContext.Response.Clear();
                throw;
            }
        }

        httpContext.Response.Body = realBody;
        held.Position = 0;
        await held.CopyToAsync(realBody, cancellationToken);
        await AuthorizeEndpoint.TouchAsync(
            services.GetRequiredService<AgentClientStore>(), verdict.Grant!.ApplicationId, StorableTime.Now(clock),
            services.GetRequiredService<ILoggerFactory>());
    }
}
