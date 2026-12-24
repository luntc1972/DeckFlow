using Reason = DeckFlow.Core.Agent.AgentPackageVerificationReason;

namespace DeckFlow.Core.Agent;

public sealed partial class AgentRevisionWorkflow
{
    /// <summary>Attaches selected Spellbook evidence to a preview whose base is still current.</summary>
    public AgentRunStoreResult<AgentRevisionPreview> AttachPackageEvidence(
        string runId, string previewId, Guid evidenceId) =>
        _store.AttachPackageEvidence(runId, previewId, evidenceId, (state, preview) => RefreshPreview(state, preview));

    /// <summary>Plans the next package check action from the committed run and preview.</summary>
    public AgentRunStoreResult<AgentPackageCheckPlan> PlanPackageCheck(string runId, string previewId) =>
        _store.ReadPackageCheck(runId, previewId,
            (state, preview, observations, catalog) => PlanPackageCheck(state, preview, observations, catalog));

    /// <summary>Plans after an observation error using the charge for that observation.</summary>
    public AgentRunStoreResult<AgentPackageCheckPlan> PlanPackageCheck(
        string runId, string previewId, AgentErrorCode observationError, bool? observationCharged) =>
        _store.ReadPackageCheck(runId, previewId,
            (state, preview, observations, catalog) =>
                PlanPackageCheck(state, preview, observations, catalog, observationError, observationCharged == true));

    private AgentPackageCheckPlan PlanPackageCheck(
        AgentRunState state, AgentRevisionPreview preview, Func<AgentRunStore.PackageObservations> readObservations,
        Func<IReadOnlyDictionary<Guid, AgentRunCatalogCard>?> readCatalog,
        AgentErrorCode? observationError = null, bool observationCharged = false)
    {
        var mode = state.RunSpec.Mode;
        var packages = state.RunSpec.Constraints.RequiredPackages.Where(package => package.RequiresSpellbookEvidence).ToArray();
        if (mode == AgentMode.Analyze || packages.Length == 0)
        {
            return new(AgentPackageCheckAction.NothingToDo, AgentPackageVerificationPolicy.Derive(new(NotRequired: true)));
        }

        var candidate = preview.Candidate.Revision;
        if (mode == AgentMode.Build && !AgentRunStore.IsDeckComplete(candidate.Entries))
        {
            return new(AgentPackageCheckAction.NothingToDo, AgentPackageVerificationPolicy.Derive(new(Deferred: true)));
        }

        var unsupported = packages.Select(AgentComboInventory.GetUnsupportedPackageReason).ToArray();
        var unsupportedReason = unsupported.FirstOrDefault(reason => reason is not null) switch
        {
            AgentSpellbookPackageReason.QuantityAboveOne => Reason.QuantityAboveOne,
            AgentSpellbookPackageReason.RequiredConditionsPresent => Reason.RequiredConditionsPresent,
            _ => (Reason?)null
        };
        var facts = new AgentPackageVerificationPolicy.Facts(
            AllUnsupported: unsupported.All(reason => reason is not null),
            UnsupportedReason: unsupportedReason,
            PackageCardsMissing: packages.Where((_, index) => unsupported[index] is null)
                .Any(package => !AgentComboInventory.HasRequiredCards(candidate.Entries, package)),
            BaseNotCurrent: preview.Changes.BaseRevisionId != state.CurrentRevisionId);
        if (facts.AllUnsupported || facts.PackageCardsMissing)
        {
            return new(AgentPackageCheckAction.None, AgentPackageVerificationPolicy.Derive(facts));
        }

        var request = EvaluationRequest(state, preview.Baseline, preview.Candidate, final: mode == AgentMode.Build);
        if (facts.BaseNotCurrent
            && !AgentPackageEvidenceSelection.Select(request, candidate, preview.Candidate.PackageEvidence, []).IsPin)
        {
            return new(AgentPackageCheckAction.None, AgentPackageVerificationPolicy.Derive(facts));
        }

        var observations = readObservations();
        var selection = AgentPackageEvidenceSelection.Select(request, candidate, preview.Candidate.PackageEvidence, observations.Evidence);
        if (selection.IsPin)
        {
            return new(AgentPackageCheckAction.Pinned, AgentPackageVerificationPolicy.Derive(facts, selection));
        }

        if (selection.HasConflict)
        {
            return new(AgentPackageCheckAction.None, AgentPackageVerificationPolicy.Derive(facts, selection));
        }

        if (selection.Selected is { } selected)
        {
            return new(AgentPackageCheckAction.Attach, AgentPackageVerificationPolicy.Derive(facts, selection), selected.EvidenceId);
        }

        var latest = observations.Latest;
        if (latest?.Evidence is { } evidence)
        {
            // Why: The gate returns only fixed diagnostics, safe to expose without sealed settings.
            latest = latest with { EvidenceDiagnostic = AgentEvaluationEvidence.Check(request, candidate, evidence, allowPartial: true) };
        }

        if (latest is null && observationError is { } error)
        {
            return new(AgentPackageCheckAction.None, AgentPackageVerificationPolicy.UnrecordedObservation(error, observationCharged));
        }

        var blocker = PackageObservationBlocker(state, preview, readCatalog);
        return new(blocker is null ? AgentPackageCheckAction.Observe : AgentPackageCheckAction.None,
            AgentPackageVerificationPolicy.Derive(facts with { ObservationBlocker = blocker }, selection, latest),
            Candidate: blocker is null ? candidate : null);
    }

    private static Reason? PackageObservationBlocker(
        AgentRunState state, AgentRevisionPreview preview, Func<IReadOnlyDictionary<Guid, AgentRunCatalogCard>?> readCatalog)
    {
        // Why: The stored evaluation already classifies inherited conform-step violations as Diagnostic.
        if (preview.Evaluation.Gates.Any(gate => gate.Status == AgentEvaluationGateStatus.Failed)
            || state.RunSpec.Mode is not (AgentMode.Tune or AgentMode.Trim or AgentMode.Build))
        {
            return Reason.OtherGateFailed;
        }

        var catalog = readCatalog();
        var names = preview.Candidate.Revision.Entries.Select(card => card.CardId).Distinct()
            .Select(id => catalog?.GetValueOrDefault(id)?.Name).ToArray();
        if (names.Any(string.IsNullOrWhiteSpace))
        {
            return Reason.CardNameMissing;
        }

        if (names.Distinct(StringComparer.Ordinal).Count() != names.Length)
        {
            return Reason.CardNameDuplicate;
        }

        var authorization = state.RunSpec.Authorization;
        if (!AgentRunAuthorization.AllowsSpellbookObservation(authorization.Providers))
        {
            return Reason.NoSpellbookPermission;
        }

        return state.GetChargedCost().Observations >= authorization.Budget.Limits.Observations
            ? Reason.NoObservationBudget : null;
    }
}
