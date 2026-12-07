using System.Net;
using System.Text.Json.Serialization;
using Auth.Server.Account;
using Auth.Server.Api;
using Auth.Server.Audit;
using Auth.Server.Network;
using Auth.Server.RateLimiting;
using Auth.Server.Requests;
using Auth.Server.Tenancy;

namespace Auth.Server.ApiKeys;

/// <summary>The request of <c>POST /auth/keys/verify</c>, for the description: the handler reads the members itself.</summary>
public sealed record KeyVerificationRequest(string Key, [property: JsonPropertyName("client_ip")] string? ClientIp);

/// <summary>
/// The answer of a verification: every member when <see cref="Active"/>, only <c>{"active":false}</c> otherwise (spec 0020 → step 7).
/// </summary>
public sealed record KeyVerificationResponse(
    bool Active,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? KeyId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? OrgId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Permissions = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ExpiresAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? CacheFor = null);

/// <summary>Marks an operation that takes the verifier header, for the OpenAPI description.</summary>
public sealed class VerifierHeaderMetadata;

/// <summary>
/// <c>POST /auth/keys/verify</c> (spec 0020). Mapped only while the feature is on; called by a product backend with the verifier secret.
/// Steps 3 to 7 of the spec, in order: the secret is configured, the header matches (or the caller's wrong-secret limit), the body, the
/// end client's refusal slot, the verification. The key is never echoed, logged or written.
/// </summary>
public static class ApiKeyEndpoints
{
    /// <summary>The longest time a backend may reuse an answer (Decision 4 of the spec).</summary>
    public const int MaxCacheSeconds = 30;

    public const string RefusalLimitPolicy = "api_key_refusals";

    private static readonly IResult Inactive = new AccountResults.NoStoreResult(StatusCodes.Status200OK, new KeyVerificationResponse(false));

    public static IEndpointRouteBuilder MapApiKeyApi(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapPost(ApiKeyPaths.Verify, VerifyAsync)
            .WithTags("API keys")
            .WithDescription(
                "Verifies an API key for a product backend (spec 0020). The backend forwards the key it received and the end client's address "
                + "(`client_ip`), and sends the verifier secret in `Auth-Core-Verifier`. An active key is answered with its id, company, "
                + "permissions (those the manifest still declares), expiry and `cache_for`, the seconds the backend may reuse the answer (at most "
                + "30, never past the expiry). Any other key, whatever the reason, is `{\"active\":false}`. Too many refused keys from one end "
                + "client, or wrong secrets from one caller, are `429`.")
            .ReadsJson<KeyVerificationRequest>()
            .Produces<KeyVerificationResponse>()
            .ProducesError(StatusCodes.Status400BadRequest, TenancyErrors.InvalidRequest)
            .ProducesError(StatusCodes.Status401Unauthorized, ApiKeyErrors.InvalidVerifier)
            .ProducesError(StatusCodes.Status503ServiceUnavailable, ApiKeyErrors.ApiKeysUnavailable)
            .WithMetadata(new VerifierHeaderMetadata());
        return app;
    }

    public static async Task<IResult> VerifyAsync(
        HttpContext context,
        ApiKeyFeature feature,
        ApiKeyLimits limits,
        ApiKeySettings settings,
        ApiKeyVerifier verifier,
        ManifestHolder holder,
        AuditLog audit,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Step 3.
        if (!feature.Available)
        {
            return Error(StatusCodes.Status503ServiceUnavailable, ApiKeyErrors.ApiKeysUnavailable);
        }

        var caller = ApiKeyAddress.Normalize(ClientAddress.Of(context));
        var callerText = caller?.ToString() ?? ClientAddress.Unknown;

        // Step 4: before the body is read. Only wrong or missing secrets count against the caller.
        if (!feature.VerifierMatches(context.Request.Headers[ApiKeyPaths.VerifierHeader]))
        {
            var callerPartition = ClientAddress.PartitionOf(caller);
            var slot = limits.WrongVerifier.TryReserve(callerPartition, ApiKeySettings.WrongVerifierPerMinute);
            if (!slot.Allowed)
            {
                return new TooManyRequestsResult(slot.RetryAfterSeconds);
            }

            if (limits.VerifierAudit.ShouldRecord(slot.Overflow ? ReservingLimiter.OverflowPartition : callerPartition))
            {
                await audit.WriteAloneAsync(
                    new AuditEntry
                    {
                        Kind = AuditKinds.ApiKeyVerificationRefused,
                        ClientIp = callerText,
                        Details = new Dictionary<string, object?> { ["reason"] = RefusalReasons.InvalidVerifier, ["caller_ip"] = callerText },
                    },
                    cancellationToken: CancellationToken.None);
            }

            return Error(StatusCodes.Status401Unauthorized, ApiKeyErrors.InvalidVerifier);
        }

        // Step 5.
        if (await JsonObjectBody.ReadObjectAsync(context.Request, cancellationToken) is not { } fields
            || !fields.TryAnyString("key", out var key))
        {
            return ApiResults.InvalidRequest();
        }

        IPAddress? endClient = caller;
        if (fields.Has("client_ip"))
        {
            if (!fields.TryAnyString("client_ip", out var clientIp) || !ApiKeyAddress.TryParse(clientIp, out var parsed))
            {
                return ApiResults.InvalidRequest();
            }

            endClient = parsed;
        }

        var endClientText = endClient?.ToString() ?? ClientAddress.Unknown;

        // Step 6: a refusal slot of the end client, before any lookup or hash; given back when the key is active.
        var partition = ClientAddress.PartitionOf(endClient);
        var reservation = limits.Refusals.TryReserve(partition, settings.RefusalsPerMinute);
        if (!reservation.Allowed)
        {
            if (limits.RefusalLimitAudit.ShouldRecord(reservation.Overflow ? ReservingLimiter.OverflowPartition : partition))
            {
                await audit.WriteAloneAsync(
                    new AuditEntry
                    {
                        Kind = AuditKinds.RateLimitHit,
                        ClientIp = endClientText,
                        Details = new Dictionary<string, object?> { ["policy"] = RefusalLimitPolicy, ["limit"] = settings.RefusalsPerMinute },
                    },
                    cancellationToken: CancellationToken.None);
            }

            return new TooManyRequestsResult(reservation.RetryAfterSeconds);
        }

        // Step 7. The slot is kept only when a refusal verdict was produced: an active key, a lookup that failed (the database is down)
        // or a request that was cancelled gives it back, so that an outage cannot lock the end clients out.
        var refused = false;
        KeyVerdict verdict;
        try
        {
            verdict = await verifier.VerifyAsync(key, cancellationToken);
            refused = verdict is not { Active: true, Key: not null };
        }
        finally
        {
            if (!refused)
            {
                limits.Refusals.Refund(reservation);
            }
        }

        if (verdict is { Active: true, Key: { } active })
        {
            var secondsLeft = (long)Math.Floor((active.ExpiresAt - clock.GetUtcNow()).TotalSeconds);
            var catalog = holder.Current.Catalog;
            return new AccountResults.NoStoreResult(
                StatusCodes.Status200OK,
                new KeyVerificationResponse(
                    true,
                    active.Id,
                    active.CompanyId,
                    [.. active.Permissions.Where(catalog.Accepts)],
                    ApiKeyFormat.Timestamp(active.ExpiresAt),
                    (int)Math.Max(1, Math.Min(MaxCacheSeconds, secondsLeft))));
        }

        var details = new Dictionary<string, object?> { ["reason"] = verdict.Reason, ["caller_ip"] = callerText };
        if (verdict.Key is { } matched)
        {
            details["key_id"] = matched.Id;
        }

        await audit.WriteAloneAsync(
            new AuditEntry
            {
                Kind = AuditKinds.ApiKeyVerificationRefused,
                OrgId = verdict.Key?.CompanyId,
                ClientIp = endClientText,
                Details = details,
            },
            cancellationToken: CancellationToken.None);
        return Inactive;
    }

    private static AccountResults.NoStoreResult Error(int status, string code) => new AccountResults.NoStoreResult(status, new { error = code, docs_url = ErrorCatalog.DocsUrl(code) });
}
