namespace DeckFlow.Core.Agent;

public sealed partial class AgentRunStore
{
    internal AgentRunStoreResult<AgentRevisionRollback> RestoreAncestor(
        string runId, Guid expectedCurrentId, Guid targetId, bool userAuthorized,
        Func<AgentRunState, AgentDeckRevision, AgentDeckRevision, AgentEvidence<AgentComboInventory>?,
            AgentEvaluationResult> assess, bool selectTargetEvidence = true)
    {
        Guid? reservationId = null;
        if (!userAuthorized)
        {
            var reserved = ReserveRevisionProposal(runId, expectedCurrentId, forRollback: true);
            if (reserved.Error is { } reserveError)
            {
                return AgentRunStoreResult<AgentRevisionRollback>.Failure(reserveError);
            }
            reservationId = reserved.Value!.ReservationId;
        }

        AgentRevisionRollback? rollback = null;
        AgentErrorCode? rejection = null;
        string? reason = null;
        var result = Update(runId, (runDirectory, state) =>
        {
            EnsureAnalyzeOperationAvailable(state);
            EnsureCurrentRevision(state, expectedCurrentId);
            var current = LoadRevision(runDirectory, state, expectedCurrentId)
                ?? throw new StoreException(AgentErrorCode.RevisionNotFound);
            var target = ReadAncestor(runDirectory, state, current, targetId);
            var evidence = selectTargetEvidence
                ? SelectRevisionPackageEvidence(runDirectory, state, target,
                    LoadAppliedPreview(runDirectory, state, targetId)).Evidence
                : null;
            var evaluation = assess(state, current, target, evidence);
            var now = RevisionTime;
            if (reservationId is { } id)
            {
                rejection = AgentRevisionWorkflow.EvaluationRejection(evaluation, requireProgress: false);
                if (now >= state.RunSpec.Authorization.Budget.Deadline)
                {
                    rejection = AgentErrorCode.DeadlineExpired;
                }
                state = WithCompletedReservation(state, id, rejection is null
                    ? AgentReservationStatus.Succeeded : AgentReservationStatus.Failed);
            }

            var next = StoreRevisionArtifact(runDirectory, state, evaluation, out var hash);
            if (rejection is not null)
            {
                reason = rejection == AgentErrorCode.DeadlineExpired
                    ? "The sealed deadline has expired."
                    : evaluation.Reason;
                return RecordDecision(next, AgentOperation.Reject, targetId, now, reason, [hash], refusalCode: rejection);
            }

            rollback = new AgentRevisionRollback { Revision = target, Evaluation = evaluation };
            var rationale = userAuthorized
                ? $"User authorization restored this ancestor. {evaluation.Reason}"
                : $"Model rollback restored this ancestor after validation. {evaluation.Reason}";
            return RestoreRevision(next, targetId, current.RevisionId, now, rationale, [hash]);
        });

        if (result.Error is { } error)
        {
            if (reservationId is { } id)
            {
                Complete(runId, id, AgentReservationStatus.Failed);
            }
            return AgentRunStoreResult<AgentRevisionRollback>.Failure(error);
        }
        return rejection is { } code
            ? AgentRunStoreResult<AgentRevisionRollback>.Failure(code) with { Diagnostic = reason }
            : AgentRunStoreResult<AgentRevisionRollback>.Success(rollback!);
    }

    private static AgentDeckRevision ReadAncestor(
        string runDirectory, AgentRunState state, AgentDeckRevision current, Guid targetId)
    {
        for (var id = current.BaseRevisionId; id is { } parentId;)
        {
            var parent = LoadRevision(runDirectory, state, parentId)
                ?? throw new StoreException(AgentErrorCode.RevisionNotFound);
            if (parentId == targetId)
            {
                return parent;
            }
            id = parent.BaseRevisionId;
        }
        throw new StoreException(AgentErrorCode.InvalidRunInput);
    }

    private static AgentRunState RestoreRevision(
        AgentRunState state, Guid targetId, Guid previousId, DateTimeOffset now,
        string? rationale = null, IReadOnlyList<string>? evidenceHashes = null) =>
        RecordDecision(state with { CurrentRevisionId = targetId }, AgentOperation.Rollback,
            previousId, now, rationale, evidenceHashes);
}
