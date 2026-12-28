using System.Text.Json;

namespace DeckFlow.Core.Agent;

public sealed partial class AgentRunStore
{
    internal DateTimeOffset RevisionTime => _timeProvider.GetUtcNow();

    /// <summary>Lets callers outside Core hash deck entries in the store's canonical format, preserving entry order.</summary>
    public static string ComputeDeckContentHash(IReadOnlyList<AgentCardQuantity> entries) =>
        RevisionContentHash(entries.Select(entry => new { entry.CardId, entry.Quantity, entry.Zone }));

    internal static string RevisionContentHash<T>(T value) =>
        AgentHash.Sha256(CanonicalBytes(value));

    internal AgentRunStoreResult<AgentReservation> ReserveRevisionProposal(
        string runId, Guid baseId, string? previewId = null, bool reuseReservation = true, bool forRollback = false)
    {
        AgentReservation? reservation = null;
        var result = Update(runId, (_, state) =>
        {
            if (forRollback)
            {
                EnsureAnalyzeOperationAvailable(state);
            }
            EnsureVersionTarget(state, baseId);
            if (previewId is not null && reuseReservation)
            {
                reservation = state.Reservations.LastOrDefault(entry => entry.PreviewKey == previewId
                    && entry.Status is AgentReservationStatus.Pending or AgentReservationStatus.Succeeded);
                if (reservation is not null)
                {
                    return state;
                }
            }

            reservation = CreateReservation(state, AgentOperation.Preview, RevisionTime) with { PreviewKey = previewId };
            return state with { Reservations = [.. state.Reservations, reservation] };
        });
        return result.Error is { } error
            ? AgentRunStoreResult<AgentReservation>.Failure(error)
            : AgentRunStoreResult<AgentReservation>.Success(reservation!);
    }

    internal AgentRunStoreResult<AgentRevisionPreview> ReadRevisionPreview(string runId, string previewId) =>
        WithLockedState(runId, create: false, (runDirectory, _, state) =>
            AgentRunStoreResult<AgentRevisionPreview>.Success(LoadRevisionPreview(runDirectory, state!, previewId)));

    internal AgentRunStoreResult<AgentRevisionPreview> SaveRevisionPreview(
        string runId, AgentRevisionPreview preview, Guid? reservationId, Guid? replaceCandidateId = null,
        IReadOnlyList<AgentPreviewStrategicAssessment>? strategicAssessments = null,
        Func<AgentRunState, AgentRevisionPreview, AgentRevisionPreview>? refreshEvaluation = null,
        Func<AgentRunState, AgentRevisionPreview, AgentRevisionPreview>? decisionRefresh = null)
    {
        AgentRevisionPreview saved = preview;
        var result = Update(runId, (runDirectory, state) =>
        {
            if (!reservationId.HasValue && strategicAssessments is { Count: > 0 })
            {
                // Why: A cache hit can update judgments even when its baseline is no longer current.
                var cached = LoadRevisionPreview(runDirectory, state, preview.Id);
                state = WithGoalJudgments(state, cached, strategicAssessments);
                saved = refreshEvaluation!(state, ResolvePreviewPackageEvidence(runDirectory, state, cached, cached));
                return RefreshJudgmentProposals(runDirectory, state, cached);
            }

            EnsureVersionTarget(state, preview.Changes.BaseRevisionId);
            AgentRevisionPreview? existing = null;
            if (state.RevisionPreviews.ContainsKey(preview.Id)
                && (reservationId.HasValue || state.RunSpec.Mode != AgentMode.Analyze))
            {
                existing = LoadRevisionPreview(runDirectory, state, preview.Id);
            }

            if (reservationId.HasValue && existing is not null)
            {
                if (existing.Candidate.Revision.RevisionId != replaceCandidateId)
                {
                    saved = existing;
                    state = WithCompletedReservation(state, reservationId.Value, AgentReservationStatus.Succeeded);
                    if (strategicAssessments is { Count: > 0 })
                    {
                        state = WithGoalJudgments(state, saved, strategicAssessments);
                        saved = refreshEvaluation!(state, ResolvePreviewPackageEvidence(runDirectory, state, saved, saved));
                        return RefreshJudgmentProposals(runDirectory, state, existing);
                    }

                    return state;
                }
            }

            if (reservationId is { } reservedId)
            {
                state = WithCompletedReservation(state, reservedId, AgentReservationStatus.Succeeded);
                if (state.RunSpec.Mode == AgentMode.Analyze)
                {
                    state = StoreAnalyzeVersion(runDirectory, state, preview.Candidate.Revision,
                        preview.Changes.BaseRevisionId, AgentAnalyzeVersionSource.Preview);
                }
            }
            else if (!state.RevisionPreviews.ContainsKey(preview.Id))
            {
                throw new StoreException(AgentErrorCode.RevisionPreviewNotFound);
            }

            if (strategicAssessments is { Count: > 0 })
            {
                // Why: The preview's current candidate and both judgments must be committed together.
                state = WithGoalJudgments(state, saved, strategicAssessments);
                saved = refreshEvaluation!(state, saved);
            }

            if (state.RunSpec.Mode != AgentMode.Analyze && refreshEvaluation is not null)
            {
                if (!reservationId.HasValue && existing!.Candidate.Revision.RevisionId != saved.Candidate.Revision.RevisionId)
                {
                    throw new StoreException(AgentErrorCode.StaleRevision);
                }

                // Why: A package attachment may have committed since the draft was assessed.
                saved = refreshEvaluation(state, ResolvePreviewPackageEvidence(runDirectory, state, saved,
                    reservationId.HasValue ? null : existing));
            }

            state = ReplacePreviewArtifact(runDirectory, state, saved) with
            {
                BuildPreviewOrder = reservationId.HasValue && state.RunSpec.Mode == AgentMode.Build
                    ? [.. state.BuildPreviewOrder ?? [], preview.Id]
                    : state.BuildPreviewOrder
            };
            return strategicAssessments is { Count: > 0 } ? RefreshJudgmentProposals(runDirectory, state, saved) : state;
        });
        return result.Error is { } error
            ? AgentRunStoreResult<AgentRevisionPreview>.Failure(error)
            : AgentRunStoreResult<AgentRevisionPreview>.Success(saved);

        AgentRunState RefreshJudgmentProposals(string directory, AgentRunState state, AgentRevisionPreview judged) =>
            RefreshOpenProposals(directory, state,
                [judged.Baseline.Revision.RevisionId, judged.Candidate.Revision.RevisionId], decisionRefresh);
    }

    internal AgentRunStoreResult<AgentRunState> DecideRevisionPreview(
        string runId, string previewId, Func<AgentRunState, AgentRevisionPreview, AgentRevisionPreview>? assess = null,
        string? rationale = null, string? expectedPreviewHash = null)
    {
        AgentErrorCode? rejection = null;
        string? rejectionReason = null;
        var result = Update(runId, (runDirectory, state) =>
        {
            if (assess is not null)
            {
                EnsureAnalyzeOperationAvailable(state);
            }
            var preview = LoadRevisionPreview(runDirectory, state, previewId);
            var hash = state.RevisionPreviews[previewId];
            if (expectedPreviewHash is not null && (preview.Changes is null || preview.Candidate?.Revision is null))
            {
                throw new StoreException(AgentErrorCode.StateCorrupt);
            }

            EnsureProposalDecisionAvailable(state, preview, ref rejectionReason, hash, expectedPreviewHash);
            var assessmentState = state;
            if (expectedPreviewHash is not null)
            {
                if (!HasCompletePreviewEvaluation(preview))
                {
                    throw new StoreException(AgentErrorCode.StateCorrupt);
                }

                assessmentState = WithAvailableGoalRecords(state);
                if (IsPreviewEvaluationBehind(assessmentState, preview))
                {
                    rejectionReason = "The stored evaluation of this proposal is out of date.";
                    throw new StoreException(AgentErrorCode.StaleRevision);
                }
            }
            var now = RevisionTime;
            var revision = preview.Candidate.Revision;
            if (assess is not null)
            {
                try
                {
                    preview = ResolvePreviewPackageEvidence(runDirectory, state, preview, preview);

                    preview = assess(assessmentState, preview);
                    state = StoreRevisionArtifact(runDirectory, state, preview, out hash);
                    if (state.RunSpec.Mode != AgentMode.Analyze)
                    {
                        state = state with
                        {
                            RevisionPreviews = new Dictionary<string, string>(state.RevisionPreviews) { [previewId] = hash }
                        };
                    }
                    rejection = AgentRevisionWorkflow.EvaluationRejection(preview.Evaluation);
                    if (rejection is null)
                    {
                        return ApplyRevision(runDirectory, state, preview.Changes.BaseRevisionId, revision, now,
                            preview.Evaluation.Reason, [hash], reuseStored: true);
                    }
                    rejectionReason = preview.Evaluation.Reason;
                }
                catch (StoreException exception) when (exception.Error is AgentErrorCode.DeadlineExpired
                    or AgentErrorCode.BudgetExhausted or AgentErrorCode.InvalidRunInput)
                {
                    rejection = exception.Error;
                    rejectionReason = $"Apply failed with {rejection}.";
                }
            }

            return RecordDecision(state, AgentOperation.Reject, revision.RevisionId, now,
                rejectionReason ?? rationale ?? preview.Evaluation.Reason, [hash], refusalCode: rejection);
        });
        return result.Error is null && rejection is { } code
            ? AgentRunStoreResult<AgentRunState>.Failure(code) with { Diagnostic = rejectionReason }
            : result with { Diagnostic = rejectionReason };
    }

    private static void EnsureProposalDecisionAvailable(
        AgentRunState state, AgentRevisionPreview? preview, ref string? diagnostic,
        string? hash = null, string? expectedPreviewHash = null)
    {
        if (preview is null)
        {
            return;
        }

        var (_, decision) = AgentProposalStatusRule.Status(
            state, preview.Changes.BaseRevisionId, preview.Candidate.Revision.RevisionId);
        if (decision is not null)
        {
            throw new StoreException(AgentErrorCode.ProposalAlreadyDecided);
        }

        if (state.RunSpec.Mode != AgentMode.Analyze && preview.Changes.BaseRevisionId != state.CurrentRevisionId)
        {
            diagnostic = "The preview's base is no longer the current revision.";
            throw new StoreException(AgentErrorCode.StaleRevision);
        }

        if (expectedPreviewHash is not null && !string.Equals(expectedPreviewHash, hash, StringComparison.Ordinal))
        {
            diagnostic = "The agent evaluated this proposal again after it was shown.";
            throw new StoreException(AgentErrorCode.StaleRevision);
        }
    }

    /// <summary>Reads the proposals and decisions from the captured run state and its immutable preview blobs.</summary>
    public AgentRunStoreResult<IReadOnlyList<AgentStoredProposal>> ReadProposals(AgentRunState state) =>
        WithRun(state.RunId.ToString("D"), (runDirectory, _) =>
            AgentRunStoreResult<IReadOnlyList<AgentStoredProposal>>.Success(ProjectProposals(runDirectory, state)));

    private static AgentRevisionPreview? FindProposalForRevision(string runDirectory, AgentRunState state, Guid revisionId) =>
        ProjectProposals(runDirectory, state)
            .FirstOrDefault(proposal => proposal.Preview.Candidate.Revision.RevisionId == revisionId)?.Preview;

    private static IReadOnlyList<AgentStoredProposal> ProjectProposals(string runDirectory, AgentRunState state)
    {
        // A missing preview index is empty; every indexed preview must be complete.
        var indexed = state with { RevisionPreviews = state.RevisionPreviews ?? new Dictionary<string, string>() };
        return AgentStoredProposalProjector.Project(indexed, hash =>
        {
            if (string.IsNullOrEmpty(hash))
            {
                throw new StoreException(AgentErrorCode.StateCorrupt);
            }
            return LoadRevisionArtifact<AgentRevisionPreview>(runDirectory, hash);
        });
    }

    internal AgentRunStoreResult<AgentRevisionPreview?> ReadAppliedPreview(string runId, Guid revisionId) =>
        WithLockedState(runId, create: false, (runDirectory, _, state) =>
            AgentRunStoreResult<AgentRevisionPreview?>.Success(LoadAppliedPreview(runDirectory, state!, revisionId)));

    private static AgentRevisionPreview? LoadAppliedPreview(string directory, AgentRunState state, Guid revisionId)
    {
        var hash = state.Decisions.LastOrDefault(decision =>
            decision.Operation == AgentOperation.Apply && decision.RevisionId == revisionId)?.EvidenceHashes.FirstOrDefault();
        return hash is null ? null : LoadRevisionArtifact<AgentRevisionPreview>(directory, hash);
    }

    internal static AgentRevisionPreview LoadRevisionPreview(string runDirectory, AgentRunState state, string previewId) =>
        state.RevisionPreviews?.TryGetValue(previewId, out var hash) == true
            ? LoadRevisionArtifact<AgentRevisionPreview>(runDirectory, hash)
            : throw new StoreException(AgentErrorCode.RevisionPreviewNotFound);

    internal static T LoadRevisionArtifact<T>(string runDirectory, string hash) where T : class
    {
        var bytes = ReadVerifiedBlob(BlobPath(runDirectory, hash), hash)
            ?? throw new StoreException(AgentErrorCode.StateCorrupt);
        return JsonSerializer.Deserialize<T>(bytes, JsonOptions)
            ?? throw new StoreException(AgentErrorCode.StateCorrupt);
    }

    private AgentRunState StoreRevisionArtifact<T>(
        string runDirectory, AgentRunState state, T artifact, out string hash)
    {
        hash = WriteBlob(runDirectory, JsonSerializer.SerializeToElement(artifact, JsonOptions));
        return state.BlobHashes.Contains(hash) ? state : state with { BlobHashes = [.. state.BlobHashes, hash] };
    }
}
