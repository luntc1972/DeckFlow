namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Describes a goal without verified satisfaction.</summary>
public sealed record AgentUnmetRequirement
{
    /// <summary>Gets the goal index.</summary>
    public int GoalIndex { get; init; }

    /// <summary>Gets the goal kind.</summary>
    public AgentGoalKind Kind { get; init; }

    /// <summary>Gets the evaluation status.</summary>
    public AgentGoalEvaluationStatus Status { get; init; }

    /// <summary>Gets the reason as untrusted text.</summary>
    public required string Reason { get; init; }

    /// <summary>Gets the reported bounds result, when measured.</summary>
    public bool? MeetsBounds { get; init; }
}
