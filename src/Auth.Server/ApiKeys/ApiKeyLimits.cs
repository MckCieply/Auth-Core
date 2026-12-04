namespace Auth.Server.ApiKeys;

/// <summary>
/// The in-memory limits of spec 0020, one set per instance (ADR 0001): the refusal limit per end-client partition (step 6), the limit of
/// wrong or missing verifier secrets per caller partition (step 4), and the two dedups of their audit rows. A singleton.
/// </summary>
public sealed class ApiKeyLimits(TimeProvider clock)
{
    public ReservingLimiter Refusals { get; } = new(clock);

    public ReservingLimiter WrongVerifier { get; } = new(clock);

    /// <summary>The <c>rate_limit.hit</c> rows with <c>policy</c> <c>api_key_refusals</c>.</summary>
    public KeyedAuditDedup RefusalLimitAudit { get; } = new(clock);

    /// <summary>The <c>api_key.verification_refused</c> rows with <c>reason</c> <c>invalid_verifier</c>.</summary>
    public KeyedAuditDedup VerifierAudit { get; } = new(clock);
}
