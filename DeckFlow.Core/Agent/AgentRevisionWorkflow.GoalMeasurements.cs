namespace DeckFlow.Core.Agent;

public sealed partial class AgentRevisionWorkflow
{
    /// <summary>Measures a registered analyze import and its parent when a producer and budget are available.</summary>
    public async Task<AgentRunStoreResult<AgentDeckRevision>> MeasureImportAsync(
        string runId, Guid importedRevisionId, CancellationToken cancellationToken = default)
    {
        var opened = _store.Open(runId);
        if (opened.Value is not { } state)
        {
            return Fail<AgentDeckRevision>(opened.Error ?? AgentErrorCode.StateCorrupt, opened.Diagnostic);
        }

        if (state.RunSpec.Mode != AgentMode.Analyze
            || !state.AnalyzeVersions.TryGetValue(importedRevisionId, out var version)
            || version.Source != AgentAnalyzeVersionSource.Import)
        {
            return Fail<AgentDeckRevision>(AgentErrorCode.InvalidRunInput);
        }

        var candidate = _store.ReadRevision(runId, importedRevisionId);
        if (candidate.Value is not { } revision || _goalEvidenceProducer is not { } producer)
        {
            return candidate;
        }

        var parent = _store.ReadRevision(runId, version.ParentVersionId);
        if (parent.Value is not { } baseline)
        {
            return parent;
        }

        var measured = await MeasurePairAsync(runId, state, baseline, revision, producer,
            preview: null, retry: false, cancellationToken);
        return measured.Error is { } error ? Fail<AgentDeckRevision>(error, measured.Diagnostic) : candidate;
    }

    private async Task<AgentRunStoreResult<AgentRevisionPreview>> MeasurePreviewAsync(
        string runId, AgentRunState state, AgentRunStoreResult<AgentRevisionPreview> saved,
        AgentRevisionEvidence? baselineEvidence, IAgentGoalEvidenceProducer producer, bool retry,
        CancellationToken cancellationToken)
    {
        var preview = saved.Value!;
        var measured = await MeasurePairAsync(runId, state, preview.Baseline.Revision, preview.Candidate.Revision,
            producer, preview, retry, cancellationToken);
        if (measured.Error is { } error)
        {
            return Fail<AgentRevisionPreview>(error, measured.Diagnostic);
        }

        return measured.Value
            ? Evaluate(runId, preview.Id, baselineEvidence ?? CallerEvidenceFrom(preview.Baseline),
                CallerEvidenceFrom(preview.Candidate))
            : saved;
    }

    private async Task<AgentRunStoreResult<bool>> MeasurePairAsync(
        string runId, AgentRunState state, AgentDeckRevision baseline, AgentDeckRevision candidate,
        IAgentGoalEvidenceProducer producer, AgentRevisionPreview? preview, bool retry, CancellationToken cancellationToken)
    {
        var indexes = Enumerable.Range(0, state.RunSpec.Goals.Count)
            .Where(index => AgentGoalKinds.IsProducerMeasured(state.RunSpec.Goals[index].Kind)
                && producer.GoalKinds.Contains(state.RunSpec.Goals[index].Kind))
            .ToArray();
        if (indexes.Length == 0
            || (state.RunSpec.Mode == AgentMode.Build
                && !AgentRunStore.IsDeckComplete(candidate.Entries))
            || !AgentDeckValidator.IsWithinSealedPool(state.RunSpec, candidate.Entries)
            || (retry && ChangeDeck(state.RunSpec, baseline.Entries, preview!.Changes).Issue is not null))
        {
            return AgentRunStoreResult<bool>.Success(false);
        }

        // Why: Unknown goals already require measurement, and a finalized run cannot reserve a refresh.
        if (retry && !preview!.Evaluation.Goals.Any(goal => goal.Status == AgentGoalEvaluationStatus.Unknown
                && indexes.Contains(goal.GoalIndex))
            && (state.Finalization is not null
                || !await producer.HasOutdatedEvidenceAsync(state, baseline, candidate, indexes, cancellationToken)))
        {
            return AgentRunStoreResult<bool>.Success(false);
        }

        var target = new AgentGoalMeasurementTarget
        {
            PreviewId = preview?.Id,
            BaselineRevisionId = baseline.RevisionId,
            CandidateRevisionId = candidate.RevisionId
        };
        var reserved = _store.ReserveGoalMeasurement(runId, target, state.RunSpec.Authorization.KnowledgeSource, retry);
        if (reserved.Error is AgentErrorCode.BudgetExhausted or AgentErrorCode.StaleRevision)
        {
            return AgentRunStoreResult<bool>.Success(false);
        }

        if (reserved.Error is { } reservationError)
        {
            return Fail<bool>(reservationError, reserved.Diagnostic);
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
                // Why: The version was already stored and remains usable without measured evidence.
                var failed = _store.Complete(runId, reservationId, AgentReservationStatus.Failed);
                return failed.Error is { } failure
                    ? Fail<bool>(failure, failed.Diagnostic)
                    : AgentRunStoreResult<bool>.Success(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            completed = measurements.Values.All(goals => goals.Count == indexes.Length && indexes.All(goals.ContainsKey))
                ? _store.CompleteGoalMeasurement(runId, reservationId, measurements, RefreshDecisionPreview)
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
            return Fail<bool>(failed.Error ?? error, failed.Diagnostic ?? completed.Diagnostic);
        }

        return AgentRunStoreResult<bool>.Success(true);
    }

    internal static AgentEvaluationRevision MergeGoalEvidence(AgentRunState state, AgentEvaluationRevision revision)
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
        var reuseNotices = new Dictionary<int, string>();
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
                // Why: Only report reuse for evidence that actually participates in this evaluation.
                if (measurement.Reused && measurement.OmissionReason is { } failure)
                {
                    reuseNotices[index] =
                        $"reused an earlier measurement from {observation.ObservedAt:O} after a later omission with reason \"{failure}\".";
                }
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
            GoalEvidenceOmissions = omissions,
            GoalEvidenceReuseNotices = reuseNotices
        };
    }

    internal static AgentRevisionEvidence WithoutCallerGoalsWithStoredJudgments(
        AgentRunState state, Guid revisionId, AgentRevisionEvidence evidence)
    {
        if (!state.GoalJudgments.TryGetValue(revisionId, out var judgments))
        {
            return evidence;
        }

        return evidence with
        {
            Goals = evidence.Goals.Where(goal => !judgments.ContainsKey(goal.Key))
                .ToDictionary(goal => goal.Key, goal => goal.Value)
        };
    }

    internal static AgentRevisionEvidence CallerEvidenceFrom(AgentEvaluationRevision revision) =>
        new() { Goals = revision.CallerGoalEvidence ?? revision.GoalEvidence, Packages = revision.PackageEvidence };
}
