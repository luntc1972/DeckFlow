using System.Text.Json;
using DeckFlow.Core.Knowledge;

namespace DeckFlow.Core.Agent;

public sealed partial class AgentRunStore
{
    /// <summary>
    /// Builds an outcome from the run's stored state and decisions without calling providers.
    /// This method reports stored evaluations, and callers that need current eligibility for an unfinished Build deck
    /// should use <see cref="AgentRevisionWorkflow.BuildOutcome"/>.
    /// </summary>
    /// <param name="runId">The run to summarize.</param>
    /// <param name="inventory">Optional inventory of known paths to assess against the applied changes.</param>
    /// <returns>The final outcome, or a snapshot of the current deck and available evidence for an open run.</returns>
    public AgentRunStoreResult<AgentRunOutcome> BuildOutcome(string runId, AgentComboInventory? inventory = null) =>
        BuildOutcome(runId, inventory, evaluateBuildDeck: null);

    internal AgentRunStoreResult<AgentRunOutcome> BuildOutcome(string runId, AgentComboInventory? inventory,
        Func<AgentRunState, AgentDeckRevision, AgentRevisionPreview?, bool, AgentEvaluationResult>? evaluateBuildDeck) =>
        WithLockedState(runId, create: false, (runDirectory, _, state) =>
            AgentRunStoreResult<AgentRunOutcome>.Success(BuildOutcome(runDirectory, state!, inventory, evaluateBuildDeck)));

    internal AgentRunOutcome BuildOutcome(string runDirectory, AgentRunState state, AgentComboInventory? inventory,
        Func<AgentRunState, AgentDeckRevision, AgentRevisionPreview?, bool, AgentEvaluationResult>? evaluateBuildDeck,
        Func<string, AgentEvaluationResult>? readRequiredFinishEvidence = null)
    {
        var selectedId = state.Finalization?.SelectedRevisionId ?? state.CurrentRevisionId;
        var selected = LoadRevision(runDirectory, state, selectedId)
            ?? throw new StoreException(AgentErrorCode.RevisionNotFound);
        var selectedLineage = new HashSet<Guid> { selectedId };
        for (var parentId = selected.BaseRevisionId; parentId is { } id;)
        {
            if (!selectedLineage.Add(id))
            {
                throw new StoreException(AgentErrorCode.StateCorrupt);
            }

            var parent = LoadRevision(runDirectory, state, id)
                ?? throw new StoreException(AgentErrorCode.RevisionNotFound);
            parentId = parent.BaseRevisionId;
        }

        var proofDiagnostics = state.ObservationHealth.Any(health =>
            health.Tool == "spellbook" && !string.IsNullOrWhiteSpace(health.Reason))
            ? ReadSpellbookProofDiagnostics(runDirectory, state)
            : [];
        var uncertainties = state.ObservationHealth.Select(health =>
        {
            var status = $"Observation '{health.Tool}' from {health.Source} reported {health.Status}.";
            // Why: Spellbook proof diagnostics use fixed application sentences.
            return proofDiagnostics.Contains((health.Tool, health.ParameterHash, health.ObservedAt, health.Status, health.Reason))
                ? $"{status} {health.Reason}"
                : status;
        }).ToList();
        var applied = new List<AgentAppliedRevisionOutcome>();
        AgentRevisionPreview? selectedPreview = null;
        foreach (var decision in state.Decisions.Where(decision => decision.Operation == AgentOperation.Apply))
        {
            var preview = ReadOutcomeEvidence<AgentRevisionPreview>(runDirectory, decision);
            if (decision.RevisionId == selectedId)
            {
                selectedPreview = preview;
            }

            applied.Add(SummarizeApplied(runDirectory, state, decision, preview, inventory, uncertainties,
                selectedLineage.Contains(decision.RevisionId)));
        }

        var selectedInventory = ReadOutcomePackageInventory(runDirectory, state, selected, selectedPreview);

        var blockers = AgentComboInventory.GetRequiredPackageBlockers(state.RunSpec, selected.Entries, selectedInventory);
        var lost = state.RunSpec.Constraints.RequiredPackages.Where(package =>
            !AgentComboInventory.HasRequiredCards(selected.Entries, package)).Select(package => package.Id).ToArray();
        var unverified = blockers.Except(lost, StringComparer.Ordinal).ToArray();
        uncertainties.AddRange(unverified.Select(id =>
            selectedInventory?.Proof?.PackageResults.Any(result => result.PackageId == id
                && result.Status == AgentSpellbookPackageStatus.NotListed) == true
                ? $"Required package '{id}' was not listed by Spellbook."
                : $"Required package '{id}' could not be verified."));

        var assessment = selectedPreview;
        var evaluation = assessment?.Evaluation;
        if (state.Finalization is not null)
        {
            var finish = state.Decisions.LastOrDefault(decision => decision.Operation == AgentOperation.Finish
                && decision.RevisionId == selectedId);
            evaluation = readRequiredFinishEvidence is null
                ? ReadOutcomeEvidence<AgentEvaluationResult>(runDirectory, finish)
                : readRequiredFinishEvidence(finish?.EvidenceHashes.FirstOrDefault()
                    ?? throw new StoreException(AgentErrorCode.StateMissing));
        }
        else
        {
            var lastAttempt = state.Decisions.LastOrDefault(decision =>
                (decision.Operation is AgentOperation.Apply or AgentOperation.Reject)
                && decision.CurrentRevisionId == selectedId);
            if (lastAttempt?.Operation == AgentOperation.Reject
                && ReadOutcomeEvidence<AgentRevisionPreview>(runDirectory, lastAttempt) is { } rejected
                && rejected.Changes.BaseRevisionId == selectedId
                && rejected.Evaluation.Decision != AgentEvaluationDecision.Accepted)
            {
                assessment = rejected;
                evaluation = rejected.Evaluation;
            }
        }

        if (state.RunSpec.Mode == AgentMode.Build && state.Finalization is null && assessment == selectedPreview)
        {
            // Why: A final candidate can be evaluated and blocked before any apply attempt.
            // Older runs have reservation order as a fallback for previews without a recorded save order.
            var latest = (state.BuildPreviewOrder ?? []).Reverse()
                .Concat(state.Reservations.Reverse()
                    .Where(reservation => reservation.Status == AgentReservationStatus.Succeeded)
                    .Select(reservation => reservation.PreviewKey)
                    .OfType<string>())
                .Where(state.RevisionPreviews.ContainsKey)
                .Select(id => LoadRevisionPreview(runDirectory, state, id))
                .FirstOrDefault(preview => preview.Changes.BaseRevisionId == selectedId);
            if (latest is not null && latest.Evaluation.Decision != AgentEvaluationDecision.Accepted)
            {
                assessment = latest;
                evaluation = latest.Evaluation;
            }
        }

        var budgetError = state.Finalization is null ? GetOutcomeBudgetError(state) : null;
        AgentEvaluationResult? draftEvaluation = null;
        // Why: Current evidence can invalidate a complete deck or reveal unknowns on a draft.
        if (evaluateBuildDeck is not null && state.RunSpec.Mode == AgentMode.Build && state.Finalization is null
            && budgetError is null)
        {
            var complete = IsDeckComplete(selected.Entries);
            var current = evaluateBuildDeck(state, selected, selectedPreview, complete);
            // Why: A draft keeps its stored evaluation and uses current evidence only for uncertainties.
            if (!complete)
            {
                draftEvaluation = current;
            }
            // Why: An eligible deck keeps the stored stopping reason until it is finalized.
            else if (current.StoppingReason != AgentEvaluationStoppingReason.AlreadySatisfied)
            {
                evaluation = current;
            }
        }

        if (evaluation is not null)
        {
            uncertainties.AddRange(Unknowns(evaluation));
        }
        else if (state.RunSpec.Goals.Count > 0)
        {
            uncertainties.Add("No stored evaluation establishes the status of the run's goals.");
        }

        if (assessment is not null)
        {
            NoteDegradedEvidence(assessment.Baseline, uncertainties);
            NoteDegradedEvidence(assessment.Candidate, uncertainties);
        }

        // Why: Append only current draft uncertainties that the outcome has not already captured.
        if (draftEvaluation is not null)
        {
            uncertainties.AddRange(Unknowns(draftEvaluation).Except(uncertainties, StringComparer.Ordinal));
        }

        return new AgentRunOutcome
        {
            SelectedRevisionId = selectedId,
            IsFinalized = state.Finalization is not null,
            Decklist = selected.Entries.OrderBy(card => card.Zone).ThenBy(card => card.CardId).ToArray(),
            AppliedRevisions = applied.ToArray(),
            PreservedRequiredPackageIds = state.RunSpec.Constraints.RequiredPackages.Select(package => package.Id)
                .Except(blockers, StringComparer.Ordinal).ToArray(),
            LostRequiredPackageIds = lost,
            UnverifiedRequiredPackageIds = unverified,
            StoppingReason = budgetError is not null
                ? AgentEvaluationStoppingReason.Exhausted
                : evaluation?.StoppingReason ?? (state.RunSpec.Mode == AgentMode.Build
                    ? AgentEvaluationStoppingReason.Blocked : null),
            Uncertainties = uncertainties.Distinct(StringComparer.Ordinal).ToArray()
        };

        static IEnumerable<string> Unknowns(AgentEvaluationResult result) =>
            result.Gates.Where(gate => gate.Status == AgentEvaluationGateStatus.Unknown)
                .Select(gate => gate.Reason)
                .Concat(result.Goals.Where(goal => goal.Status == AgentGoalEvaluationStatus.Unknown)
                    .Select(goal => $"Goal {goal.GoalIndex}: {goal.Reason}"));
    }

    private static HashSet<(string Tool, string ParameterHash, DateTimeOffset ObservedAt, AgentEvidenceStatus Status, string Reason)>
        ReadSpellbookProofDiagnostics(string runDirectory, AgentRunState state)
    {
        var observations = state.Reservations.Where(reservation => reservation.Operation == AgentOperation.Observe)
            .Select(reservation => reservation.ReservationId).ToHashSet();
        var diagnostics = new HashSet<(string, string, DateTimeOffset, AgentEvidenceStatus, string)>();
        foreach (var hash in state.BlobHashes)
        {
            var bytes = ReadVerifiedBlob(BlobPath(runDirectory, hash), hash);
            if (bytes is null)
            {
                continue;
            }

            using var document = JsonDocument.Parse(bytes);
            var blob = document.RootElement;
            if (blob.ValueKind != JsonValueKind.Object || !blob.TryGetProperty("comboInventory", out _)
                || !blob.TryGetProperty("evidenceId", out var evidenceId) || evidenceId.ValueKind != JsonValueKind.String
                || !evidenceId.TryGetGuid(out var id) || !observations.Contains(id))
            {
                continue;
            }

            var evidence = blob.Deserialize<AgentEvidence<JsonElement>>(JsonOptions);
            if (evidence is { Tool: "spellbook", Provider: AgentProvider.Spellbook, ComboInventory.Proof: not null }
                && !string.IsNullOrWhiteSpace(evidence.Diagnostic))
            {
                diagnostics.Add((evidence.Tool, evidence.ParameterHash, evidence.ObservedAt, evidence.Status, evidence.Diagnostic));
            }
        }

        return diagnostics;
    }

    private static AgentAppliedRevisionOutcome SummarizeApplied(
        string runDirectory, AgentRunState state, AgentRunDecision decision, AgentRevisionPreview? preview,
        AgentComboInventory? inventory, List<string> uncertainties, bool isInSelectedLineage)
    {
        var revision = LoadRevision(runDirectory, state, decision.RevisionId)
            ?? throw new StoreException(AgentErrorCode.RevisionNotFound);
        var parentId = revision.BaseRevisionId ?? throw new StoreException(AgentErrorCode.StateCorrupt);
        var parent = LoadRevision(runDirectory, state, parentId)
            ?? throw new StoreException(AgentErrorCode.RevisionNotFound);
        var adds = preview?.Changes.Adds ?? AddedQuantities(parent, revision);
        var removes = preview?.Changes.Removes ?? AddedQuantities(revision, parent);
        if (removes.Count > 0)
        {
            inventory ??= UsableInventory(preview?.Baseline.PackageEvidence, parent)
                ?? ReadLatestComboInventory(runDirectory, state, parent);
        }

        var removalOutcomes = removes.Select(card =>
        {
            var impact = inventory?.AssessRemoval(card.CardId, revision.Entries) ?? new AgentComboRemovalImpact();
            if (!impact.AbsenceKnown)
            {
                uncertainties.Add($"Combo paths for removal of {card.CardId:D} in revision {revision.RevisionId:D} may be incomplete.");
            }

            return new AgentRemovedCardOutcome { Card = card, ComboImpact = impact };
        }).ToArray();
        return new AgentAppliedRevisionOutcome
        {
            RevisionId = revision.RevisionId,
            BaseRevisionId = parentId,
            IsInSelectedLineage = isInSelectedLineage,
            Adds = adds,
            Removes = removalOutcomes,
            Rationale = preview?.Rationale
        };
    }

    private static IReadOnlyList<AgentCardQuantity> AddedQuantities(AgentDeckRevision before, AgentDeckRevision after) =>
        after.Entries.Select(card => card with
        {
            Quantity = card.Quantity - before.Entries.Where(entry => entry.CardId == card.CardId && entry.Zone == card.Zone)
                .Sum(entry => entry.Quantity)
        }).Where(card => card.Quantity > 0).OrderBy(card => card.Zone).ThenBy(card => card.CardId).ToArray();

    private static T? ReadOutcomeEvidence<T>(string runDirectory, AgentRunDecision? decision) where T : class =>
        decision?.EvidenceHashes.FirstOrDefault() is { } hash ? LoadRevisionArtifact<T>(runDirectory, hash) : null;

    private AgentComboInventory? ReadOutcomePackageInventory(
        string directory, AgentRunState state, AgentDeckRevision revision, AgentRevisionPreview? preview)
    {
        var slot = preview?.Candidate.PackageEvidence;
        if (state.Finalization is { PackageEvidenceId: null })
        {
            return UsableInventory(slot, revision)
                ?? (NeedsSpellbookEvidence(state) ? ReadLatestComboInventory(directory, state, revision) : null);
        }

        var selected = ReadRevisionPackageEvidence(directory, state, revision, () => preview);
        if (state.Finalization is not null || selected.HasConflict || selected.Evidence?.Result?.Proof is not null)
        {
            return selected.Evidence?.Result;
        }

        var request = PackageEvidenceRequest(state, preview?.Baseline);
        return ReadableInventory(slot)
            ?? (NeedsSpellbookEvidence(state) ? ReadableInventory(ReadLatestComboEvidence(directory, state, revision)) : null);

        AgentComboInventory? ReadableInventory(AgentEvidence<AgentComboInventory>? evidence) =>
            evidence is not { Result.Proof: not null } || AgentPackageEvidenceSelection.IsReadable(request, revision, evidence)
                ? UsableInventory(evidence, revision)
                : null;
    }

    private static AgentComboInventory? UsableInventory(
        AgentEvidence<AgentComboInventory>? evidence, AgentDeckRevision revision) =>
        evidence is
        {
            Provider: AgentProvider.Spellbook,
            Status: AgentEvidenceStatus.Available or AgentEvidenceStatus.Partial or AgentEvidenceStatus.NoData,
            Freshness: AgentEvidenceFreshness.Fresh,
            Result.MatchesDeckRevision: true
        } && (evidence.DeckHash is null || (evidence.DeckHash == revision.DeckHash
            && evidence.DeckRevisionId == revision.RevisionId && evidence.IntentRevisionId == revision.IntentRevisionId))
            ? evidence.Result : null;

    private static void NoteDegradedEvidence(AgentEvaluationRevision revision, List<string> uncertainties)
    {
        uncertainties.AddRange(revision.GoalEvidence.Where(entry => !entry.Value.CanAssessRequiredGoal())
            .Select(entry => $"Goal {entry.Key} evidence for revision {revision.Revision.RevisionId:D}: "
                + $"{entry.Value.Status}, {entry.Value.Freshness}, {entry.Value.Completeness}."));
        if (revision.PackageEvidence is { } packages && !packages.CanAssessRequiredGoal())
        {
            uncertainties.Add($"Package evidence for revision {revision.Revision.RevisionId:D}: "
                + $"{packages.Status}, {packages.Freshness}, {packages.Completeness}.");
        }
    }

    internal static bool IsDeckComplete(IReadOnlyList<AgentCardQuantity> entries) =>
        entries.Sum(entry => (long)entry.Quantity) == DeckLegality.CommanderDeckSize;

    internal AgentErrorCode? GetOutcomeBudgetError(AgentRunState state)
    {
        var charged = state.GetChargedCost();
        var seal = state.RunSpec.Authorization.Budget;
        if (_timeProvider.GetUtcNow() >= seal.Deadline)
        {
            return AgentErrorCode.DeadlineExpired;
        }

        return charged.Proposals >= seal.Limits.Proposals || charged.AcceptedRevisions >= seal.Limits.AcceptedRevisions
            ? AgentErrorCode.BudgetExhausted : null;
    }
}
