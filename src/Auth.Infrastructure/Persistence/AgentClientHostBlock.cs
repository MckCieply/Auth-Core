namespace Auth.Infrastructure.Persistence;

/// <summary>Spec 0023 → Operator commands: a host the operator blocked, lowercase.</summary>
public sealed class AgentClientHostBlock
{
    public required string Host { get; init; }

    public required DateTimeOffset BlockedAt { get; init; }
}
