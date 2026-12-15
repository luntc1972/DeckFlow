namespace DeckFlow.Core.Agent;

/// <summary>A model's qualitative assessment of a strategic goal.</summary>
public sealed record AgentStrategicJudgment
{
    /// <summary>Gets the model's assessment.</summary>
    public required AgentQualitativeAssessment Assessment { get; init; }

    /// <summary>Gets the reason for the assessment.</summary>
    public required string Reason { get; init; }
}

/// <summary>Model judgments for one sealed strategic goal on both sides of a preview.</summary>
public sealed record AgentPreviewStrategicAssessment
{
    /// <summary>Gets the zero-based index of the sealed strategic goal.</summary>
    public required int GoalIndex { get; init; }

    /// <summary>Gets the judgment of the baseline revision.</summary>
    public required AgentStrategicJudgment Baseline { get; init; }

    /// <summary>Gets the judgment of the candidate revision.</summary>
    public required AgentStrategicJudgment Candidate { get; init; }

    /// <summary>Checks that optional preview judgments are complete and identify distinct sealed strategic goals.</summary>
    public static bool AreValidFor(AgentRunSpec spec, IReadOnlyList<AgentPreviewStrategicAssessment>? assessments)
    {
        if (assessments is null)
        {
            return true;
        }

        var seen = new HashSet<int>();
        foreach (var assessment in assessments)
        {
            if (assessment is null || assessment.GoalIndex < 0 || assessment.GoalIndex >= spec.Goals.Count
                || spec.Goals[assessment.GoalIndex].Kind != AgentGoalKind.StrategicAssessment
                || !seen.Add(assessment.GoalIndex) || !IsValid(assessment.Baseline) || !IsValid(assessment.Candidate))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValid(AgentStrategicJudgment? judgment) =>
        judgment is not null && Enum.IsDefined(judgment.Assessment)
        && !string.IsNullOrWhiteSpace(judgment.Reason) && judgment.Reason.Length <= 2048;
}

/// <summary>A strategic judgment and its stored evidence identity.</summary>
public sealed record AgentRecordedStrategicJudgment
{
    /// <summary>Gets the recorded judgment.</summary>
    public required AgentStrategicJudgment Judgment { get; init; }

    /// <summary>Gets the time at which the run recorded the judgment.</summary>
    public required DateTimeOffset RecordedAt { get; init; }

    /// <summary>Gets the identity reused when reading the judgment as evidence.</summary>
    public required Guid EvidenceId { get; init; }
}
