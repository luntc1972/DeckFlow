namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Describes the state of one budget counter.</summary>
public sealed record AgentBudgetCounterSnapshot
{
    /// <summary>Gets the sealed limit.</summary>
    public int Limit { get; init; }

    /// <summary>Gets the amount charged.</summary>
    public int Used { get; init; }

    /// <summary>Gets the remaining amount.</summary>
    public int Remaining { get; init; }

    /// <summary>Gets whether this counter is spent.</summary>
    public bool Exhausted { get; init; }
}
