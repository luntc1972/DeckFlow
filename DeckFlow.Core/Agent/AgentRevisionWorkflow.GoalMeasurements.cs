namespace DeckFlow.Core.Agent;

public sealed partial class AgentRevisionWorkflow
{
    private async Task<AgentRunStoreResult<AgentRevisionPreview>> MeasurePreviewAsync(
        string runId, AgentRunState state, AgentRunStoreResult<AgentRevisionPreview> saved,
        AgentRevisionEvidence? baselineEvidence, IAgentGoalEvidenceProducer producer, bool retry,
        CancellationToken cancellationToken)
    {
        var preview = saved.Value!;
        var baseline = preview.Baseline.Revision;
        var candidate = preview.Candidate.Revision;
        var indexes = Enumerable.Range(0, state.RunSpec.Goals.Count)
            .Where(index => state.RunSpec.Goals[index].Kind is AgentGoalKind.RoleCount or AgentGoalKind.Castability
                && producer.GoalKinds.Contains(state.RunSpec.Goals[index].Kind))
            .ToArray();
        if (indexes.Length == 0
            || (retry && !preview.Evaluation.Goals.Any(goal => goal.Status == AgentGoalEvaluationStatus.Unknown
                && indexes.Contains(goal.GoalIndex)))
            || !AgentDeckValidator.IsWithinSealedPool(state.RunSpec, candidate.Entries)
            || (retry && ChangeDeck(state.RunSpec, baseline.Entries, preview.Changes).Issue is not null))
        {
            return saved;
        }

        var target = new AgentGoalMeasurementTarget
        {
            PreviewId = preview.Id,
            BaselineRevisionId = baseline.RevisionId,
            CandidateRevisionId = candidate.RevisionId
        };
        var reserved = _store.ReserveGoalMeasurement(runId, target, state.RunSpec.Authorization.KnowledgeSource, retry);
        if (reserved.Error is AgentErrorCode.BudgetExhausted or AgentErrorCode.StaleRevision)
        {
            return saved;
        }

        if (reserved.Error is { } reservationError)
        {
            return Fail<AgentRevisionPreview>(reservationError, reserved.Diagnostic);
        }

        var reservationId = reserved.Value!.ReservationId;
        AgentRunStoreResult<AgentRunState> completed;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>> measurements;
            try
            {
                measurements = await producer.MeasureAsync(state, baseline, candidate, indexes, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Why: The preview is already stored and can be replayed to retry measurement.
                var failed = _store.Complete(runId, reservationId, AgentReservationStatus.Failed);
                return failed.Error is { } failure
                    ? Fail<AgentRevisionPreview>(failure, failed.Diagnostic)
                    : saved;
            }

            cancellationToken.ThrowIfCancellationRequested();
            completed = measurements.Values.All(goals => goals.Count == indexes.Length && indexes.All(goals.ContainsKey))
                ? _store.CompleteGoalMeasurement(runId, reservationId, measurements)
                : Fail<AgentRunState>(AgentErrorCode.InvalidRunInput, "Goal measurement results must match the requested indexes.");
        }
        catch
        {
            _store.Complete(runId, reservationId, AgentReservationStatus.Failed);
            throw;
        }

        if (completed.Error is { } error)
        {
            var failed = _store.Complete(runId, reservationId, AgentReservationStatus.Failed);
            return Fail<AgentRevisionPreview>(failed.Error ?? error, failed.Diagnostic ?? completed.Diagnostic);
        }

        return Evaluate(runId, preview.Id, baselineEvidence ?? CallerEvidenceFrom(preview.Baseline),
            CallerEvidenceFrom(preview.Candidate));
    }

    private static AgentEvaluationRevision MergeGoalEvidence(AgentRunState state, AgentEvaluationRevision revision)
    {
        var revisionId = revision.Revision.RevisionId;
        state.GoalJudgments.TryGetValue(revisionId, out var judgments);
        state.GoalMeasurements.TryGetValue(revisionId, out var measurements);
        if (judgments is null && measurements is null)
        {
            return revision;
        }

        // Why: Replays and apply must distinguish caller evidence from stored judgments and measurements.
        var callerGoals = revision.CallerGoalEvidence ?? revision.GoalEvidence;
        var evidence = new Dictionary<int, AgentEvidence<AgentGoalObservation>>(callerGoals);
        var omissions = new Dictionary<int, string>();
        if (judgments is not null)
        {
            foreach (var (index, recorded) in judgments)
            {
                if (callerGoals.ContainsKey(index))
                {
                    continue;
                }

                var observation = new AgentGoalObservation
                {
                    Assessment = recorded.Judgment.Assessment,
                    Reason = recorded.Judgment.Reason
                };
                evidence[index] = AgentGoalEvidenceEnvelope.Create(state.RunSpec, revision.Revision,
                    AgentGoalKind.StrategicAssessment, observation, producerVersion: "1", recorded.RecordedAt)
                    with
                { EvidenceId = recorded.EvidenceId };
            }
        }

        foreach (var (index, measurement) in measurements ?? new Dictionary<int, AgentGoalMeasurement>())
        {
            if (evidence.ContainsKey(index))
            {
                continue;
            }

            if (measurement.Evidence is { } observation)
            {
                evidence[index] = observation;
            }
            else if (measurement.OmissionReason is { } reason)
            {
                omissions[index] = reason;
            }
        }

        return revision with
        {
            CallerGoalEvidence = callerGoals,
            GoalEvidence = evidence,
            GoalEvidenceOmissions = omissions
        };
    }

    private static AgentRevisionEvidence CallerEvidenceFrom(AgentEvaluationRevision revision) =>
        new() { Goals = revision.CallerGoalEvidence ?? revision.GoalEvidence, Packages = revision.PackageEvidence };
}
