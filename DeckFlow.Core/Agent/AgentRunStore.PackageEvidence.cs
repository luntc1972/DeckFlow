using System.Text.Json;

namespace DeckFlow.Core.Agent;

public sealed partial class AgentRunStore
{
    internal AgentRunStoreResult<AgentPackageCheckPlan> ReadPackageCheck(
        string runId, string previewId,
        Func<AgentRunState, AgentRevisionPreview, Func<PackageObservations>,
            Func<IReadOnlyDictionary<Guid, AgentRunCatalogCard>?>, AgentPackageCheckPlan> plan) =>
        WithLockedState(runId, create: false, (directory, _, state) =>
        {
            if (RevisionTime >= state!.RunSpec.Authorization.Budget.Deadline)
            {
                return AgentRunStoreResult<AgentPackageCheckPlan>.Failure(AgentErrorCode.DeadlineExpired);
            }

            var preview = LoadRevisionPreview(directory, state, previewId);
            return AgentRunStoreResult<AgentPackageCheckPlan>.Success(plan(state, preview,
                () => ReadPackageObservations(directory, state, preview.Candidate.Revision),
                () => AgentRunCardCatalog.Merge(state, hash =>
                {
                    var bytes = ReadVerifiedBlob(BlobPath(directory, hash), hash)
                        ?? throw new StoreException(AgentErrorCode.StateCorrupt);
                    using var document = JsonDocument.Parse(bytes);
                    return document.RootElement.Clone();
                })));
        });

    internal AgentRunStoreResult<AgentRevisionPreview> AttachPackageEvidence(
        string runId, string previewId, Guid evidenceId,
        Func<AgentRunState, AgentRevisionPreview, AgentRevisionPreview> assess)
    {
        AgentRevisionPreview? attached = null;
        var result = Update(runId, (directory, state) =>
        {
            EnsureAnalyzeOperationAvailable(state);
            var preview = LoadRevisionPreview(directory, state, previewId);
            EnsureCurrentRevision(state, preview.Changes.BaseRevisionId);
            var candidate = preview.Candidate.Revision;
            if (MissingSupportedPackageCards(state, candidate))
            {
                throw new StoreException(AgentErrorCode.InvalidRunInput);
            }

            var observations = ReadPackageObservations(directory, state, candidate).Evidence;
            var selection = SelectPackageEvidence(state, preview, preview.Candidate.PackageEvidence, observations);
            if (selection.Selected?.EvidenceId != evidenceId || !observations.Any(evidence => evidence.EvidenceId == evidenceId))
            {
                throw new StoreException(AgentErrorCode.InvalidRunInput);
            }

            attached = assess(state, WithPackageEvidence(preview, selection.Selected));
            return ReplacePreviewArtifact(directory, state, attached);
        });
        return result.Error is { } error
            ? AgentRunStoreResult<AgentRevisionPreview>.Failure(error)
            : AgentRunStoreResult<AgentRevisionPreview>.Success(attached!);
    }

    internal AgentRunStoreResult<AgentRevisionPreview> ReplayPackagePreview(
        string runId, string previewId, Func<AgentRunState, AgentRevisionPreview, AgentRevisionPreview> assess) =>
        WithLockedState(runId, create: false, (directory, _, state) =>
        {
            var stored = LoadRevisionPreview(directory, state!, previewId);
            return AgentRunStoreResult<AgentRevisionPreview>.Success(
                assess(state!, ResolvePreviewPackageEvidence(directory, state!, stored, stored)));
        });

    private AgentRevisionPreview ResolvePreviewPackageEvidence(
        string directory, AgentRunState state, AgentRevisionPreview draft, AgentRevisionPreview? stored)
    {
        var slot = stored is null ? draft.Candidate.PackageEvidence : stored.Candidate.PackageEvidence;
        var legacy = slot?.Result?.Proof is null ? slot : null;
        if (draft.Candidate.PackageEvidence is { } callerEvidence && callerEvidence.Result?.Proof is null)
        {
            legacy = callerEvidence;
        }

        var candidate = draft.Candidate.Revision;
        if (MissingSupportedPackageCards(state, candidate))
        {
            return WithPackageEvidence(draft, legacy);
        }

        IReadOnlyList<AgentEvidence<AgentComboInventory>> observations =
            draft.Changes.BaseRevisionId == state.CurrentRevisionId
                && state.RunSpec.Constraints.RequiredPackages.Any(package => package.RequiresSpellbookEvidence)
                ? ReadPackageObservations(directory, state, candidate).Evidence
                : [];
        var selection = SelectPackageEvidence(state, draft, slot, observations);
        return WithPackageEvidence(draft, selection.HasConflict ? null : selection.Selected ?? legacy);
    }

    private static bool MissingSupportedPackageCards(AgentRunState state, AgentDeckRevision candidate) =>
        state.RunSpec.Constraints.RequiredPackages.Any(package => package.RequiresSpellbookEvidence
            && AgentComboInventory.GetUnsupportedPackageReason(package) is null
            && !AgentComboInventory.HasRequiredCards(candidate.Entries, package));

    private AgentPackageEvidenceSelectionResult SelectPackageEvidence(
        AgentRunState state, AgentRevisionPreview preview, AgentEvidence<AgentComboInventory>? slot,
        IReadOnlyList<AgentEvidence<AgentComboInventory>> observations)
    {
        var request = new AgentEvaluationRequest
        {
            Spec = state.RunSpec,
            Baseline = preview.Baseline,
            EvidenceWindowStart = state.RunSpec.Authorization.Budget.StartedAt,
            EvidenceWindowEnd = RevisionTime
        };
        return AgentPackageEvidenceSelection.Select(request, preview.Candidate.Revision, slot, observations);
    }

    private static AgentRevisionPreview WithPackageEvidence(
        AgentRevisionPreview preview, AgentEvidence<AgentComboInventory>? evidence) =>
        preview with { Candidate = preview.Candidate with { PackageEvidence = evidence } };

    private AgentRunState ReplacePreviewArtifact(
        string directory, AgentRunState state, AgentRevisionPreview preview)
    {
        var stored = StoreRevisionArtifact(directory, state, preview, out var hash);
        return stored with
        {
            RevisionPreviews = new Dictionary<string, string>(state.RevisionPreviews) { [preview.Id] = hash }
        };
    }

    internal sealed record PackageObservations(
        IReadOnlyList<AgentEvidence<AgentComboInventory>> Evidence,
        AgentPackageVerificationPolicy.Attempt? Latest);

    private static PackageObservations ReadPackageObservations(
        string directory, AgentRunState state, AgentDeckRevision candidate)
    {
        var reservations = state.Reservations.Select((reservation, index) => (Reservation: reservation, Index: index))
            .Where(entry => entry.Reservation.Operation == AgentOperation.Observe
                && entry.Reservation.Status is AgentReservationStatus.Succeeded or AgentReservationStatus.Failed)
            .ToDictionary(entry => entry.Reservation.ReservationId);
        if (reservations.Count == 0)
        {
            return new([], null);
        }

        var evidence = new List<AgentEvidence<AgentComboInventory>>();
        AgentPackageVerificationPolicy.Attempt? latest = null;
        (DateTimeOffset ObservedAt, int ReservationIndex)? latestOrder = null;
        foreach (var hash in state.BlobHashes)
        {
            var bytes = ReadVerifiedBlob(BlobPath(directory, hash), hash);
            if (bytes is null)
            {
                continue;
            }

            using var document = JsonDocument.Parse(bytes);
            var blob = document.RootElement;
            if (blob.ValueKind != JsonValueKind.Object
                || !blob.TryGetProperty("evidenceId", out var evidenceId)
                || evidenceId.ValueKind != JsonValueKind.String || !evidenceId.TryGetGuid(out var id)
                || !reservations.TryGetValue(id, out var outcome))
            {
                continue;
            }

            var observation = blob.Deserialize<AgentEvidence<JsonElement>>(JsonOptions);
            if (observation is not { Tool: "spellbook", Provider: AgentProvider.Spellbook }
                || observation.DeckRevisionId != candidate.RevisionId
                || observation.IntentRevisionId != candidate.IntentRevisionId)
            {
                continue;
            }

            var succeeded = outcome.Reservation.Status == AgentReservationStatus.Succeeded;
            var converted = succeeded && observation.ComboInventory is { } inventory
                ? AgentPackageEvidence.FromObservation(observation, inventory)
                : null;
            if (converted is not null)
            {
                evidence.Add(converted);
            }

            // Why: Committed blob hashes are sorted by hash. Use the stored observation time
            // and break ties by reservation order.
            if (latestOrder is { } current && (observation.ObservedAt < current.ObservedAt
                    || observation.ObservedAt == current.ObservedAt && outcome.Index <= current.ReservationIndex))
            {
                continue;
            }

            latestOrder = (observation.ObservedAt, outcome.Index);
            latest = succeeded ? new(Evidence: converted) : new(Failure: observation switch
            {
                { Status: AgentEvidenceStatus.BudgetExpired } => AgentPackageVerificationReason.DeadlineDuringCall,
                { Status: AgentEvidenceStatus.Unavailable, Diagnostic: "Provider request cap exceeded." } =>
                    AgentPackageVerificationReason.NestedRequestLimit,
                _ => AgentPackageVerificationReason.ProviderFailure
            });
        }

        return new(evidence, latest);
    }
}
