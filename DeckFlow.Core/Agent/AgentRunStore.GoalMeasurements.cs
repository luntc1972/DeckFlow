namespace DeckFlow.Core.Agent;

public sealed partial class AgentRunStore
{
    /// <summary>Reserves one observation for the revision pair of a preview or analyze import.</summary>
    public AgentRunStoreResult<AgentReservation> ReserveGoalMeasurement(
        string runId, AgentGoalMeasurementTarget target, AgentProvider knowledgeSource) =>
        ReserveGoalMeasurement(runId, target, knowledgeSource, requireCurrentBaseline: false);

    internal AgentRunStoreResult<AgentReservation> ReserveGoalMeasurement(
        string runId, AgentGoalMeasurementTarget target, AgentProvider knowledgeSource, bool requireCurrentBaseline)
    {
        var result = Update(runId, (directory, state) =>
        {
            if (knowledgeSource != state.RunSpec.Authorization.KnowledgeSource)
            {
                throw new StoreException(AgentErrorCode.ObservationSourceMismatch);
            }

            EnsureGoalMeasurementTarget(directory, state, target);
            if (requireCurrentBaseline && target.BaselineRevisionId != state.CurrentRevisionId)
            {
                throw new StoreException(AgentErrorCode.StaleRevision);
            }

            var reservation = CreateReservation(state, AgentOperation.Observe, RevisionTime) with
            {
                GoalMeasurementTarget = target
            };
            return state with { Reservations = [.. state.Reservations, reservation] };
        });

        return result.Error is { } error
            ? AgentRunStoreResult<AgentReservation>.Failure(error)
            : AgentRunStoreResult<AgentReservation>.Success(result.Value!.Reservations[^1]);
    }

    /// <summary>Atomically completes the reservation and stores the measurements for both revisions.</summary>
    public AgentRunStoreResult<AgentRunState> CompleteGoalMeasurement(
        string runId, Guid reservationId,
        IReadOnlyDictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>> measurements,
        Func<AgentRunState, AgentRevisionPreview, AgentRevisionPreview>? decisionRefresh = null) =>
        Update(runId, (directory, state) =>
        {
            var reservation = state.Reservations.FirstOrDefault(entry => entry.ReservationId == reservationId)
                ?? throw new StoreException(AgentErrorCode.ReservationNotFound);
            if (reservation is not { Status: AgentReservationStatus.Pending, GoalMeasurementTarget: { } target })
            {
                throw new StoreException(AgentErrorCode.InvalidRunInput);
            }

            var preview = EnsureGoalMeasurementTarget(directory, state, target);
            if (measurements.Count != 2
                || !measurements.TryGetValue(target.BaselineRevisionId, out var baseline)
                || !measurements.TryGetValue(target.CandidateRevisionId, out var candidate)
                || baseline.Count == 0 || baseline.Count != candidate.Count
                || !baseline.Keys.All(candidate.ContainsKey))
            {
                throw new StoreException(AgentErrorCode.InvalidRunInput);
            }

            var source = AgentGoalEvidenceEnvelope.SourceLabel(state.RunSpec);
            var stored = new Dictionary<Guid, IReadOnlyDictionary<int, AgentGoalMeasurement>>(state.GoalMeasurements);
            foreach (var (revisionId, goals) in measurements)
            {
                var revision = preview is null
                    ? LoadRevision(directory, state, revisionId)
                    : revisionId == target.BaselineRevisionId ? preview.Baseline.Revision : preview.Candidate.Revision;
                // Why: Goal measurements require a known revision to validate the deck hash.
                if (revision is null)
                {
                    throw new StoreException(AgentErrorCode.InvalidRunInput);
                }

                var merged = stored.TryGetValue(revisionId, out var previous)
                    ? new Dictionary<int, AgentGoalMeasurement>(previous)
                    : new Dictionary<int, AgentGoalMeasurement>();
                foreach (var (goalIndex, measurement) in goals)
                {
                    // Why: Reuse depends on the hash verified when available evidence first enters the store.
                    if (goalIndex < 0 || goalIndex >= state.RunSpec.Goals.Count
                        || !AgentGoalKinds.IsProducerMeasured(state.RunSpec.Goals[goalIndex].Kind)
                        || measurement is null || measurement.Reused
                        || (measurement.Evidence is { } evidence
                            ? measurement.OmissionReason is not null || evidence.DeckRevisionId != revisionId
                                || evidence.Fingerprint.Source != source
                                || (evidence.Status == AgentEvidenceStatus.Available
                                    && !string.Equals(evidence.DeckHash, revision.DeckHash, StringComparison.Ordinal))
                            : string.IsNullOrWhiteSpace(measurement.OmissionReason)))
                    {
                        throw new StoreException(AgentErrorCode.InvalidRunInput);
                    }

                    // Why: A revision ID alone does not prove the omitted measurement would use the same deck content.
                    if (measurement.Evidence is null
                        && merged.TryGetValue(goalIndex, out var earlier)
                        && earlier.Evidence is { Status: AgentEvidenceStatus.Available, DeckHash: { } measuredHash }
                        && !string.IsNullOrWhiteSpace(measuredHash)
                        && string.Equals(measuredHash, revision.DeckHash, StringComparison.Ordinal))
                    {
                        merged[goalIndex] = measurement with { Evidence = earlier.Evidence, Reused = true };
                        continue;
                    }

                    merged[goalIndex] = measurement;
                }

                stored[revisionId] = merged;
            }

            state = WithCompletedReservation(state, reservationId, AgentReservationStatus.Succeeded) with
            {
                GoalMeasurements = stored
            };
            return RefreshOpenProposals(directory, state, measurements.Keys, decisionRefresh);
        });

    private static AgentRevisionPreview? EnsureGoalMeasurementTarget(
        string directory, AgentRunState state, AgentGoalMeasurementTarget target)
    {
        if (target.PreviewId is { } previewId)
        {
            var preview = LoadRevisionPreview(directory, state, previewId);
            if (preview.Baseline.Revision.RevisionId == target.BaselineRevisionId
                && preview.Candidate.Revision.RevisionId == target.CandidateRevisionId)
            {
                return preview;
            }
        }
        else if (state.RunSpec.Mode == AgentMode.Analyze
            && state.AnalyzeVersions.TryGetValue(target.CandidateRevisionId, out var import)
            && import.Source == AgentAnalyzeVersionSource.Import && import.ParentVersionId == target.BaselineRevisionId)
        {
            return null;
        }

        throw new StoreException(AgentErrorCode.InvalidRunInput);
    }
}
