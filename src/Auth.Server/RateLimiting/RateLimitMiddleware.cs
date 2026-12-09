using Auth.Server.Audit;
using Auth.Server.Network;

namespace Auth.Server.RateLimiting;

/// <summary>
/// Counts every request under <c>/auth/</c> (and, with the MCP feature on, the two metadata paths outside it) against the policy of its method and path, per client address, and answers
/// <c>429</c> over the limit without any other work: nothing downstream runs, so no password is evaluated and no lockout streak
/// changes. After the forwarded-headers middleware (the address is the real one) and before authentication (login is OpenIddict's,
/// inside it). A refusal is written to the audit log, at most once per partition (an address, or the /64 of an IPv6 one) and
/// policy per minute, before the answer is sent; the write never fails the request.
/// </summary>
public sealed class RateLimitMiddleware(
    RequestDelegate next, SlidingWindowLimiter limiter, RateLimitSettings settings, RateLimitAudit audit, ApiKeys.ApiKeyFeature apiKeys, Agents.McpFeature mcp)
{
    // Spec 0020 -> Limits: the switch is read once. The pipeline builds the middleware after the manifest is activated.
    private readonly bool _apiKeysOn = apiKeys.Enabled;

    // Spec 0023: read once as well.
    private readonly bool _mcpOn = mcp.Enabled;

    // With dynamic registration off the register path is unmapped (McpCorsMiddleware treats it so): its 429 has the JSON-API shape of every
    // other unmapped path, not the OAuth shape of an endpoint that does not exist.
    private readonly bool _registerMapped = mcp.Enabled && mcp.Option.DynamicRegistration;

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (settings.Enabled && RatePolicies.Classify(context.Request.Method, context.Request.Path, _apiKeysOn, _mcpOn) is { } policy)
        {
            var limit = settings.PermitPerMinute(policy);
            var partition = ClientAddress.PartitionOf(context);
            var decision = limiter.TryAcquire(policy, partition, limit);
            if (!decision.Allowed)
            {
                // Deduped on the limiter's partition (an IPv6 /64 is one source), so that no address inside it can multiply the rows;
                // above the limiter's cap that is the shared overflow partition, so that a flood from many addresses is one row per policy
                // and minute. The row still records the full address.
                if (audit.ShouldRecord(decision.Overflow ? SlidingWindowLimiter.OverflowPartition : partition, policy))
                {
                    await context.RequestServices.GetRequiredService<AuditLog>().WriteAloneAsync(
                        new AuditEntry
                        {
                            Kind = AuditKinds.RateLimitHit,
                            Details = new Dictionary<string, object?> { ["policy"] = RatePolicies.NameOf(policy), ["limit"] = limit },
                        },
                        cancellationToken: CancellationToken.None);
                }

                await (_mcpOn && RatePolicies.IsOAuthPath(context.Request.Path) && (_registerMapped || !RatePolicies.IsRegisterPath(context.Request.Path))
                    ? Agents.OAuthResults.TooManyRequests(decision.RetryAfterSeconds)
                    : new TooManyRequestsResult(decision.RetryAfterSeconds)).ExecuteAsync(context);
                return;
            }
        }

        await next(context);
    }
}
