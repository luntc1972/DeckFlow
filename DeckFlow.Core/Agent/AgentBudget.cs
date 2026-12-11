namespace DeckFlow.Core.Agent;

/// <summary>
/// User-owned cumulative limits; no implicit default budget.
/// </summary>
public sealed record AgentBudget
{
    /// <summary>Maximum observation calls.</summary>
    public int Observations { get; init; }

    /// <summary>Maximum change-set previews or validations.</summary>
    public int Proposals { get; init; }

    /// <summary>Maximum accepted revisions.</summary>
    public int AcceptedRevisions { get; init; }

    /// <summary>Maximum cumulative elapsed time.</summary>
    public TimeSpan Duration { get; init; }
}
