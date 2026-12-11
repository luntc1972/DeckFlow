namespace DeckFlow.Core.Agent;

/// <summary>
/// Maximum changes per proposal, with larger values requiring user authorization.
/// </summary>
public sealed record AgentBatchLimits
{
    /// <summary>Maximum additions per proposal.</summary>
    public int Adds { get; init; }

    /// <summary>Maximum removals per proposal.</summary>
    public int Removes { get; init; }
}
