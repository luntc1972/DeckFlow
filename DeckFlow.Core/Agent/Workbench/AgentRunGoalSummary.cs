namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Identifies a goal returned by the status command.</summary>
public sealed record AgentRunGoalSummary
{
    /// <summary>Gets the goal index.</summary>
    public int GoalIndex { get; init; }

    /// <summary>Gets the goal kind.</summary>
    public AgentGoalKind Kind { get; init; }
}
