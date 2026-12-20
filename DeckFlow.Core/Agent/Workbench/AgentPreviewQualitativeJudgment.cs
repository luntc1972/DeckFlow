namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Projects a strategic goal judgment returned by agent preview.</summary>
public sealed record AgentPreviewQualitativeJudgment
{
    /// <summary>Gets the judgment source.</summary>
    public required string Source { get; init; }

    /// <summary>Gets the goal index.</summary>
    public int GoalIndex { get; init; }

    /// <summary>Gets the goal evaluation status.</summary>
    public AgentGoalEvaluationStatus Status { get; init; }

    /// <summary>Gets the candidate assessment.</summary>
    public AgentQualitativeAssessment? CandidateAssessment { get; init; }

    /// <summary>Gets the reason as untrusted text.</summary>
    public required string Reason { get; init; }

    /// <summary>Gets the supporting evidence IDs.</summary>
    public IReadOnlyList<Guid> EvidenceIds { get; init; } = [];
}
