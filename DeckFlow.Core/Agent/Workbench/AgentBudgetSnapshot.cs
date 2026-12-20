namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Describes charged counters and the elapsed time for a run.</summary>
public sealed record AgentBudgetSnapshot
{
    /// <summary>Gets the observation counter.</summary>
    public required AgentBudgetCounterSnapshot Observations { get; init; }

    /// <summary>Gets the proposal counter.</summary>
    public required AgentBudgetCounterSnapshot Proposals { get; init; }

    /// <summary>Gets the accepted revision counter.</summary>
    public required AgentBudgetCounterSnapshot AcceptedRevisions { get; init; }

    /// <summary>Gets the sealed duration limit.</summary>
    public TimeSpan DurationLimit { get; init; }

    /// <summary>Gets the elapsed duration.</summary>
    public TimeSpan DurationUsed { get; init; }

    /// <summary>Gets the remaining duration.</summary>
    public TimeSpan DurationRemaining { get; init; }
}
