using System.Text.Json;

namespace DeckFlow.Core.Agent;

public sealed partial class AgentRunStore
{
    private AgentRunState RefreshOpenProposals(
        string directory, AgentRunState state, IEnumerable<Guid> updatedRevisionIds,
        Func<AgentRunState, AgentRevisionPreview, AgentRevisionPreview>? decisionRefresh)
    {
        if (decisionRefresh is null || state.RevisionPreviews is not { Count: > 0 } previews)
        {
            return state;
        }

        var evidenceState = WithAvailableGoalRecords(state);
        foreach (var (id, hash) in previews)
        {
            if (!IsHash(hash))
            {
                continue;
            }

            var bytes = ReadVerifiedBlob(BlobPath(directory, hash), hash);
            if (bytes is null)
            {
                continue;
            }

            AgentRevisionPreview? preview;
            try
            {
                preview = JsonSerializer.Deserialize<AgentRevisionPreview>(bytes, JsonOptions);
            }
            catch (JsonException)
            {
                continue;
            }

            if (preview is null || !HasCompletePreviewEvaluation(preview) || !string.Equals(preview.Id, id, StringComparison.Ordinal))
            {
                continue;
            }

            var candidateId = preview.Candidate.Revision.RevisionId;
            var (_, decision) = AgentProposalStatusRule.Status(state, preview.Changes.BaseRevisionId, candidateId);
            // Why: An undecided proposal on an earlier base can still be rejected or become current after rollback.
            if (decision is not null
                || (!updatedRevisionIds.Contains(preview.Baseline.Revision.RevisionId) && !updatedRevisionIds.Contains(candidateId))
                || !IsPreviewEvaluationBehind(evidenceState, preview))
            {
                continue;
            }

            var resolved = ResolvePreviewPackageEvidence(directory, state, preview, preview);
            state = ReplacePreviewArtifact(directory, state, decisionRefresh(evidenceState, resolved));
        }

        return state;
    }

    private static bool HasCompletePreviewEvaluation(AgentRevisionPreview preview) =>
        preview is
        {
            Changes: not null,
            Baseline: { Revision: not null, Validation: not null },
            Candidate: { Revision: not null, Validation: not null },
            Evaluation: not null
        };

    private static bool IsPreviewEvaluationBehind(AgentRunState state, AgentRevisionPreview preview) =>
        IsRevisionBehind(state, preview.Baseline) || IsRevisionBehind(state, preview.Candidate);

    private static bool IsRevisionBehind(AgentRunState state, AgentEvaluationRevision stored)
    {
        var callerEvidence = AgentRevisionWorkflow.CallerEvidenceFrom(stored);
        if (callerEvidence.Goals is null)
        {
            callerEvidence = new AgentRevisionEvidence();
        }

        if (state.RunSpec.Mode == AgentMode.Build)
        {
            callerEvidence = AgentRevisionWorkflow.WithoutCallerGoalsWithStoredJudgments(
                state, stored.Revision.RevisionId, callerEvidence);
        }

        // Why: The decision refresh starts with caller goals, then merges current recorded evidence.
        var merged = AgentRevisionWorkflow.MergeGoalEvidence(state, new AgentEvaluationRevision
        {
            Revision = stored.Revision,
            Validation = stored.Validation,
            GoalEvidence = callerEvidence.Goals
        });
        return !GoalMapsEqual(merged.GoalEvidence, stored.GoalEvidence)
            || !GoalMapsEqual(merged.GoalEvidenceOmissions, stored.GoalEvidenceOmissions);
    }

    private static bool GoalMapsEqual<T>(IReadOnlyDictionary<int, T>? left, IReadOnlyDictionary<int, T>? right)
    {
        if (left is null || left.Count == 0)
        {
            return right is null || right.Count == 0;
        }

        return right is not null
            && Canonicalize(JsonSerializer.SerializeToElement(left, JsonOptions)).AsSpan()
                .SequenceEqual(Canonicalize(JsonSerializer.SerializeToElement(right, JsonOptions)));
    }

    private static AgentRunState WithAvailableGoalRecords(AgentRunState state) => state with
    {
        GoalJudgments = AvailableGoalRecords(state.GoalJudgments),
        GoalMeasurements = AvailableGoalRecords(state.GoalMeasurements)
    };

    private static IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, T>> AvailableGoalRecords<T>(
        IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, T>>? records) where T : class
    {
        // Why: Legacy or incomplete records can omit a map or an individual goal record.
        if (records is null)
        {
            return new Dictionary<Guid, IReadOnlyDictionary<int, T>>();
        }

        return records.Values.All(goals => goals is not null && goals.Values.All(record => record is not null))
            ? records
            : records.Where(revision => revision.Value is not null).ToDictionary(
                revision => revision.Key,
                revision => (IReadOnlyDictionary<int, T>)revision.Value.Where(goal => goal.Value is not null)
                    .ToDictionary(goal => goal.Key, goal => goal.Value));
    }
}
