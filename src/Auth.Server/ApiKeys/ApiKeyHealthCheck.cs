using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Auth.Server.ApiKeys;

/// <summary><c>Degraded</c> while the manifest turns API keys on and the verifier secret is not valid (spec 0020 → Configuration).</summary>
public sealed class ApiKeyHealthCheck(ApiKeyFeature feature) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(feature.Enabled && !feature.Available
            ? HealthCheckResult.Degraded("API keys are on and the verifier secret is not set.")
            : HealthCheckResult.Healthy());
}
