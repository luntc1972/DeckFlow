namespace DeckFlow.Core.Agent;

/// <summary>
/// User-authorized budget provenance and absolute deadline.
/// </summary>
public sealed record AgentBudgetSeal
{
    /// <summary>User-owned cumulative limits.</summary>
    public AgentBudget Limits { get; init; } = new();

    /// <summary>Approved user budget file path.</summary>
    public string FilePath { get; init; } = string.Empty;

    /// <summary>User budget file content fingerprint.</summary>
    public string ContentHash { get; init; } = string.Empty;

    /// <summary>Budget start instant.</summary>
    public DateTimeOffset StartedAt { get; init; }

    /// <summary>Absolute deadline, including startup and retry time.</summary>
    public DateTimeOffset Deadline { get; init; }
}
