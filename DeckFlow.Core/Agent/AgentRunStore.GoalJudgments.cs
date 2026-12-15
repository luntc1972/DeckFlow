namespace DeckFlow.Core.Agent;

public sealed partial class AgentRunStore
{
    private AgentRunState WithGoalJudgments(
        AgentRunState state, AgentRevisionPreview preview, IReadOnlyList<AgentPreviewStrategicAssessment> assessments)
    {
        var recordedAt = _timeProvider.GetUtcNow();
        var stored = new Dictionary<Guid, IReadOnlyDictionary<int, AgentRecordedStrategicJudgment>>(state.GoalJudgments);
        Store(preview.Baseline.Revision.RevisionId, assessment => assessment.Baseline);
        Store(preview.Candidate.Revision.RevisionId, assessment => assessment.Candidate);
        return state with { GoalJudgments = stored };

        void Store(Guid revisionId, Func<AgentPreviewStrategicAssessment, AgentStrategicJudgment> selectJudgment)
        {
            var judgments = stored.TryGetValue(revisionId, out var previous)
                ? new Dictionary<int, AgentRecordedStrategicJudgment>(previous)
                : new Dictionary<int, AgentRecordedStrategicJudgment>();
            foreach (var assessment in assessments)
            {
                judgments[assessment.GoalIndex] = new AgentRecordedStrategicJudgment
                {
                    Judgment = selectJudgment(assessment),
                    RecordedAt = recordedAt,
                    EvidenceId = Guid.NewGuid()
                };
            }

            stored[revisionId] = judgments;
        }
    }
}
