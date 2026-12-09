using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Auth.Server.Agents;

/// <summary>Spec 0023 → Configuration and health: Degraded while the manifest asks for the feature and the configuration is not complete.</summary>
public sealed class McpHealthCheck(McpFeature feature) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(feature.Requested && !feature.Enabled
            ? HealthCheckResult.Degraded($"MCP authorization is on and {feature.Settings.ProblemKey} {feature.Settings.ProblemRule}.")
            : HealthCheckResult.Healthy());
}
