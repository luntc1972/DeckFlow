namespace DeckFlow.Core.Agent;

/// <summary>The evidence, rule and explanation for a single sealed goal.</summary>
public sealed record AgentGoalEvaluation
{
    /// <summary>Zero-based position in the sealed goal list.</summary>
    public required int GoalIndex { get; init; }

    /// <summary>The goal, including its direction, unit, priority and thresholds.</summary>
    public required AgentGoal Goal { get; init; }

    /// <summary>The measured or qualitative outcome.</summary>
    public required AgentGoalEvaluationStatus Status { get; init; }

    /// <summary>Reason the outcome was assigned.</summary>
    public required string Reason { get; init; }

    /// <summary>Numeric observations for a measured goal, when comparable.</summary>
    public AgentMeasuredCriterion? Measurement { get; init; }

    /// <summary>Candidate minus baseline in the sealed goal's units.</summary>
    public decimal? Delta { get; init; }

    /// <summary>Whether the candidate value meets the sealed floor and ceiling, when known.</summary>
    public bool? MeetsBounds { get; init; }

    /// <summary>Qualitative judgment about the baseline.</summary>
    public AgentQualitativeAssessment? BaselineAssessment { get; init; }

    /// <summary>Qualitative judgment about the proposed revision.</summary>
    public AgentQualitativeAssessment? CandidateAssessment { get; init; }

    /// <summary>Identifiers of the evidence considered for the goal.</summary>
    public IReadOnlyList<Guid> EvidenceIds { get; init; } = [];
}
