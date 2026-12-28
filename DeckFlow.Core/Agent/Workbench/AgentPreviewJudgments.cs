namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Projects the agent's strategic judgments from an evaluation.</summary>
public static class AgentPreviewJudgments
{
    /// <summary>
    /// Returns a read-only list of strategic judgments in evaluation order. Missing goals are skipped,
    /// and missing evidence IDs yield an empty evidence list.
    /// </summary>
    public static IReadOnlyList<AgentPreviewQualitativeJudgment> From(AgentEvaluationResult evaluation) =>
        Array.AsReadOnly((evaluation.Goals ?? []).OfType<AgentGoalEvaluation>()
            .Where(goal => goal.Goal?.Kind == AgentGoalKind.StrategicAssessment)
            .Select(goal => new AgentPreviewQualitativeJudgment
            {
                Source = "model judgment",
                GoalIndex = goal.GoalIndex,
                Status = goal.Status,
                CandidateAssessment = goal.CandidateAssessment,
                Reason = goal.Reason,
                EvidenceIds = goal.EvidenceIds ?? []
            }).ToArray());
}
