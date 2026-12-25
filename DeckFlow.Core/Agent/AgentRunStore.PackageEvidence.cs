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

        var resolved = ResolvePackageEvidence(directory, state, draft.Candidate.Revision, draft.Baseline,
            slot, legacy, isPreview: true, readObservations: draft.Changes.BaseRevisionId == state.CurrentRevisionId);
        return WithPackageEvidence(draft, resolved.Evidence);
    }

    /// <summary>Reads recorded or selected package evidence for a stored revision without contacting Spellbook.</summary>
    public AgentRunStoreResult<AgentRevisionPackageEvidence> ReadRevisionPackageEvidence(string runId, Guid revisionId) =>
        WithLockedState(runId, create: false, (directory, _, state) =>
        {
            var revision = LoadRevision(directory, state!, revisionId)
                ?? throw new StoreException(AgentErrorCode.StateMissing);
            return AgentRunStoreResult<AgentRevisionPackageEvidence>.Success(
                ReadRevisionPackageEvidence(directory, state!, revision,
                    () => LoadAppliedPreview(directory, state!, revisionId)));
        });

    internal AgentRunStoreResult<(AgentDeckRevision Revision, AgentRevisionPreview? Preview,
        AgentEvidence<AgentComboInventory>? Evidence)> ReadFinishCandidate(string runId, Guid revisionId) =>
        WithLockedState(runId, create: false, (directory, _, state) =>
        {
            var revision = LoadRevision(directory, state!, revisionId)
                ?? throw new StoreException(AgentErrorCode.StateMissing);
            var preview = LoadAppliedPreview(directory, state!, revisionId);
            var selected = SelectRevisionPackageEvidence(directory, state!, revision, preview);
            return AgentRunStoreResult<(AgentDeckRevision, AgentRevisionPreview?,
                AgentEvidence<AgentComboInventory>?)>.Success((revision, preview, selected.Evidence));
        });

    private AgentRevisionPackageEvidence ReadRevisionPackageEvidence(
        string directory, AgentRunState state, AgentDeckRevision revision, Func<AgentRevisionPreview?> readPreview)
    {
        if (state.Finalization is { PackageEvidenceId: { } id } finalization
            && finalization.SelectedRevisionId == revision.RevisionId)
        {
            var matches = ReadPackageObservations(directory, state, revision, id).Evidence;
            return matches.Count switch
            {
                1 => new(matches[0], false),
                0 when readPreview()?.Candidate.PackageEvidence is { } slot && slot.EvidenceId == id => new(slot, false),
                _ => throw new StoreException(AgentErrorCode.StateCorrupt)
            };
        }

        return SelectRevisionPackageEvidence(directory, state, revision, readPreview());
    }

    private AgentRevisionPackageEvidence SelectRevisionPackageEvidence(
        string directory, AgentRunState state, AgentDeckRevision revision, AgentRevisionPreview? preview)
    {
        var slot = preview?.Candidate.PackageEvidence;
        return ResolvePackageEvidence(directory, state, revision, preview?.Baseline, slot,
            slot?.Result?.Proof is null ? slot : null, isPreview: false, readObservations: true);
    }

    private AgentRevisionPackageEvidence ResolvePackageEvidence(
        string directory, AgentRunState state, AgentDeckRevision revision, AgentEvaluationRevision? baseline,
        AgentEvidence<AgentComboInventory>? slot, AgentEvidence<AgentComboInventory>? legacy,
        bool isPreview, bool readObservations)
    {
        if (MissingSupportedPackageCards(state, revision))
        {
            return new(legacy, false);
        }

        var requiresEvidence = NeedsSpellbookEvidence(state);
        if (!isPreview && !requiresEvidence)
        {
            return new(slot, false);
        }

        var request = PackageEvidenceRequest(state, baseline);
        if (!isPreview && slot?.Result?.Proof is not null)
        {
            var pin = AgentPackageEvidenceSelection.Select(request, revision, slot, []);
            if (pin.IsPin)
            {
                return new(pin.Selected, false);
            }
        }

        IReadOnlyList<AgentEvidence<AgentComboInventory>> observations = readObservations && requiresEvidence
            ? ReadPackageObservations(directory, state, revision).Evidence
            : [];
        var selection = AgentPackageEvidenceSelection.Select(request, revision, slot, observations);
        return new(selection.HasConflict ? null : selection.Selected ?? legacy, selection.HasConflict);
    }

    private static bool NeedsSpellbookEvidence(AgentRunState state) =>
        state.RunSpec.Constraints.RequiredPackages.Any(package => package.RequiresSpellbookEvidence);

    private static bool MissingSupportedPackageCards(AgentRunState state, AgentDeckRevision candidate) =>
        state.RunSpec.Constraints.RequiredPackages.Any(package => package.RequiresSpellbookEvidence
            && AgentComboInventory.GetUnsupportedPackageReason(package) is null
            && !AgentComboInventory.HasRequiredCards(candidate.Entries, package));

    private AgentPackageEvidenceSelectionResult SelectPackageEvidence(
        AgentRunState state, AgentRevisionPreview preview, AgentEvidence<AgentComboInventory>? slot,
        IReadOnlyList<AgentEvidence<AgentComboInventory>> observations) =>
        AgentPackageEvidenceSelection.Select(PackageEvidenceRequest(state, preview.Baseline),
            preview.Candidate.Revision, slot, observations);

    private AgentEvaluationRequest PackageEvidenceRequest(AgentRunState state, AgentEvaluationRevision? baseline = null) =>
        new()
        {
            Spec = state.RunSpec,
            // Why: Package evidence checks use the candidate and the evidence window.
            Baseline = baseline!,
            EvidenceWindowStart = state.RunSpec.Authorization.Budget.StartedAt,
            EvidenceWindowEnd = RevisionTime
        };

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
        string directory, AgentRunState state, AgentDeckRevision candidate, Guid? recordedId = null)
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
                || (recordedId.HasValue && id != recordedId.Value)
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
