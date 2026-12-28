namespace DeckFlow.Core.Agent;

/// <summary>Validates and evaluates typed revision proposals within a sealed run.</summary>
/// <param name="store">The authoritative local run _store.</param>
/// <param name="validator">The deck validator backed by local legality and catalog snapshots.</param>
/// <param name="canonicalNames">The local canonical ID-to-name lookup.</param>
/// <param name="goalEvidenceProducer">Optional producer for preview goal measurements.</param>
public sealed partial class AgentRevisionWorkflow(
    AgentRunStore store, AgentDeckValidator validator, IReadOnlyDictionary<Guid, string> canonicalNames,
    IAgentGoalEvidenceProducer? goalEvidenceProducer = null)
{
    private readonly AgentRunStore _store = store;
    private readonly IAgentGoalEvidenceProducer? _goalEvidenceProducer = goalEvidenceProducer;

    private IReadOnlyDictionary<Guid, string> CanonicalNames => canonicalNames;

    /// <summary>Charges and evaluates a change set, or reuses its existing preview.</summary>
    public AgentRunStoreResult<AgentRevisionPreview> Preview(
        string runId, AgentRevisionChangeSet changes, AgentRevisionEvidence? baselineEvidence = null) =>
        Preview(runId, changes, baselineEvidence, rationale: null);

    /// <summary>Previews a change set with optional untrusted proposer rationale.</summary>
    public AgentRunStoreResult<AgentRevisionPreview> Preview(
        string runId, AgentRevisionChangeSet changes, AgentRevisionEvidence? baselineEvidence, string? rationale) =>
        PreviewAsync(runId, changes, baselineEvidence, rationale, resolveCards: null).GetAwaiter().GetResult();

    /// <summary>Previews a change set and records optional model judgments for its revisions.</summary>
    public async Task<AgentRunStoreResult<AgentRevisionPreview>> PreviewAsync(
        string runId,
        AgentRevisionChangeSet changes,
        AgentRevisionEvidence? baselineEvidence,
        string? rationale,
        Func<AgentRunState, IReadOnlyList<Guid>, CancellationToken, Task<AgentRunStoreResult<AgentRevisionWorkflow>>>? resolveCards,
        CancellationToken cancellationToken = default,
        IReadOnlyList<AgentPreviewStrategicAssessment>? strategicAssessments = null)
    {
        var opened = _store.Open(runId);
        if (opened.Error is { } error)
        {
            return Fail<AgentRevisionPreview>(error, opened.Diagnostic);
        }

        var state = opened.Value!;
        strategicAssessments = strategicAssessments?.ToArray();
        if (!AgentPreviewStrategicAssessment.AreValidFor(state.RunSpec, strategicAssessments))
        {
            return Fail<AgentRevisionPreview>(AgentErrorCode.InvalidRunInput,
                "Strategic assessments require distinct sealed strategic goal indexes, named assessments, and reasons of 1 to 2,048 characters.");
        }

        var limits = state.RunSpec.Authorization.BatchLimits;
        var removalsOnly = state.RunSpec.IsRemovalsOnly();
        if (changes.BaseRevisionId == Guid.Empty)
        {
            return Fail<AgentRevisionPreview>(AgentErrorCode.InvalidChangeSet, "A change set must specify its base revision.");
        }

        if (changes.Removes.Count > limits.Removes || changes.Adds.Count > (removalsOnly ? 1 : limits.Adds))
        {
            var attempted = _store.ReserveRevisionProposal(runId, changes.BaseRevisionId);
            if (attempted.Error is { } attemptError)
            {
                return Fail<AgentRevisionPreview>(attemptError, attempted.Diagnostic);
            }
            var failed = _store.Complete(runId, attempted.Value!.ReservationId, AgentReservationStatus.Failed);
            return failed.Error is { } completionError
                ? Fail<AgentRevisionPreview>(completionError, failed.Diagnostic)
                : Fail<AgentRevisionPreview>(AgentErrorCode.InvalidChangeSet, "Change set exceeds the sealed batch bounds.");
        }

        var normalized = changes with { Adds = Ordered(changes.Adds), Removes = Ordered(changes.Removes) };
        var previewId = AgentRunStore.RevisionContentHash(normalized);
        var canResolve = resolveCards is not null && (state.RunSpec.Mode is AgentMode.Tune or AgentMode.Analyze)
            && !removalsOnly && state.RunSpec.Pool.Mode != AgentPoolMode.OriginalOnly;
        Guid[] addedIds = canResolve ? normalized.Adds.Select(card => card.CardId).Distinct().ToArray() : [];
        var unresolvedIds = addedIds.Where(id => !canonicalNames.ContainsKey(id)).ToArray();
        var existing = _store.ReadRevisionPreview(runId, previewId);
        // Earlier CLI versions could save a preview before rejecting its unresolved additions.
        var replaceCandidateId = existing.Value is { } previous && addedIds.Length > 0
            && previous.Candidate.Validation.Unknowns.Any(issue => issue.Reason == AgentDeckValidationReason.CanonicalIdentityUnknown
                && Guid.TryParse(issue.Detail, out var id) && addedIds.Contains(id))
            && AgentDeckValidator.IsWithinSealedPool(state.RunSpec, previous.Candidate.Revision.Entries)
            ? previous.Candidate.Revision.RevisionId
            : (Guid?)null;
        if (existing.Error != AgentErrorCode.RevisionPreviewNotFound && replaceCandidateId is null)
        {
            return await ReplayAsync(existing);
        }

        // Each attempt that may contact a provider must own its proposal charge.
        var reserved = _store.ReserveRevisionProposal(runId, normalized.BaseRevisionId, previewId,
            reuseReservation: unresolvedIds.Length == 0 && replaceCandidateId is null);
        if (reserved.Error is { } reserveError)
        {
            return Fail<AgentRevisionPreview>(reserveError, reserved.Diagnostic);
        }

        var reservationId = reserved.Value!.ReservationId;
        if (reserved.Value.Status == AgentReservationStatus.Succeeded)
        {
            return await ReplayAsync(_store.ReadRevisionPreview(runId, previewId));
        }

        var baseline = _store.ReadRevision(runId, normalized.BaseRevisionId);
        var reloaded = _store.Open(runId);
        if (baseline.Value is not { } baseRevision || reloaded.Value is not { } currentState)
        {
            _store.Complete(runId, reservationId, AgentReservationStatus.Failed);
            return Fail<AgentRevisionPreview>(baseline.Error ?? reloaded.Error ?? AgentErrorCode.StateCorrupt);
        }

        var (entries, issue) = ChangeDeck(currentState.RunSpec, baseRevision.Entries, normalized);
        var workflow = this;
        if (resolveCards is not null && unresolvedIds.Length > 0 && issue is null
            && AgentDeckValidator.IsWithinSealedPool(currentState.RunSpec, entries))
        {
            AgentRunStoreResult<AgentRevisionWorkflow> resolved;
            try
            {
                resolved = await resolveCards(currentState, unresolvedIds, cancellationToken);
            }
            catch
            {
                _store.Complete(runId, reservationId, AgentReservationStatus.Failed);
                throw;
            }

            if (resolved.Error is { } resolutionError)
            {
                var failed = _store.Complete(runId, reservationId, AgentReservationStatus.Failed);
                return failed.Error is { } completionError
                    ? Fail<AgentRevisionPreview>(completionError, failed.Diagnostic)
                    : Fail<AgentRevisionPreview>(resolutionError, resolved.Diagnostic);
            }

            workflow = resolved.Value!;
        }

        var candidate = new AgentDeckRevision
        {
            RevisionId = reservationId,
            BaseRevisionId = baseRevision.RevisionId,
            Entries = entries,
            DeckHash = AgentRunStore.RevisionContentHash(entries),
            IntentRevisionId = baseRevision.IntentRevisionId,
            CreatedAt = reserved.Value.CreatedAt
        };
        var preview = workflow.AssessPreview(currentState, previewId, normalized, baseRevision, candidate, baselineEvidence, null, issue,
            rationale is null ? null : AgentUntrustedText.FromProvider(rationale));
        var saved = _store.SaveRevisionPreview(runId, preview, reservationId, replaceCandidateId, strategicAssessments,
            (latest, draft) => workflow.RefreshPreview(latest, draft), workflow.RefreshDecisionPreview);
        if (saved.Error is not null)
        {
            _store.Complete(runId, reservationId, AgentReservationStatus.Failed);
        }
        // Why: The resolved workflow's producer has the canonical names for the added cards.
        return saved.Value is not null && issue is null && workflow._goalEvidenceProducer is { } producer
            ? await workflow.MeasurePreviewAsync(runId, currentState, saved, baselineEvidence, producer,
                retry: false, cancellationToken)
            : saved;

        async Task<AgentRunStoreResult<AgentRevisionPreview>> ReplayAsync(AgentRunStoreResult<AgentRevisionPreview> result)
        {
            if (result.Value is not { } cached)
            {
                return result;
            }

            var current = cached.Baseline.Revision.RevisionId == state.CurrentRevisionId;
            var replayed = strategicAssessments is { Count: > 0 }
                ? _store.SaveRevisionPreview(runId, cached, reservationId: null, strategicAssessments: strategicAssessments,
                    refreshEvaluation: (latest, draft) => RefreshPreview(latest, draft), decisionRefresh: RefreshDecisionPreview)
                : state.RunSpec.Mode == AgentMode.Analyze
                    ? AgentRunStoreResult<AgentRevisionPreview>.Success(RefreshPreview(state, cached))
                    : _store.ReplayPackagePreview(runId, cached.Id, (latest, draft) => RefreshPreview(latest, draft));
            return current && _goalEvidenceProducer is { } replayProducer && replayed.Error is null
                ? await MeasurePreviewAsync(runId, state, replayed, baselineEvidence, replayProducer,
                    retry: true, cancellationToken)
                : replayed;
        }
    }

    private AgentRevisionPreview RefreshPreview(
        AgentRunState state, AgentRevisionPreview preview, bool preferStoredJudgments = false)
    {
        var (_, issue) = ChangeDeck(state.RunSpec, preview.Baseline.Revision.Entries, preview.Changes);
        var baselineEvidence = CallerEvidenceFrom(preview.Baseline);
        var candidateEvidence = CallerEvidenceFrom(preview.Candidate);
        // Why: Build Apply must use recorded judgments for both revisions when available.
        if (preferStoredJudgments)
        {
            baselineEvidence = WithoutCallerGoalsWithStoredJudgments(state, preview.Baseline.Revision.RevisionId, baselineEvidence);
            candidateEvidence = WithoutCallerGoalsWithStoredJudgments(state, preview.Candidate.Revision.RevisionId, candidateEvidence);
        }

        return AssessPreview(state, preview.Id, preview.Changes, preview.Baseline.Revision, preview.Candidate.Revision,
            baselineEvidence, candidateEvidence, issue, preview.Rationale);
    }

    /// <summary>Re-evaluates an existing preview using observations for the exact baseline and candidate.</summary>
    public AgentRunStoreResult<AgentRevisionPreview> Evaluate(
        string runId, string previewId, AgentRevisionEvidence? baselineEvidence, AgentRevisionEvidence? candidateEvidence)
    {
        var opened = _store.Open(runId);
        var existing = _store.ReadRevisionPreview(runId, previewId);
        if (opened.Value is not { } state || existing.Value is not { } preview)
        {
            return Fail<AgentRevisionPreview>(opened.Error ?? existing.Error ?? AgentErrorCode.StateCorrupt);
        }

        var (_, issue) = ChangeDeck(state.RunSpec, preview.Baseline.Revision.Entries, preview.Changes);
        return _store.SaveRevisionPreview(runId, AssessPreview(state, previewId, preview.Changes,
            preview.Baseline.Revision, preview.Candidate.Revision, baselineEvidence, candidateEvidence, issue, preview.Rationale),
            reservationId: null, refreshEvaluation: (latest, draft) => RefreshPreview(latest, draft));
    }

    /// <summary>Compares two previews of the same baseline using compatible revision evidence.</summary>
    public AgentRunStoreResult<AgentEvaluationResult> Compare(string runId, string referenceId, string candidateId)
    {
        var opened = _store.Open(runId);
        var before = _store.ReadRevisionPreview(runId, referenceId);
        var after = _store.ReadRevisionPreview(runId, candidateId);
        if (opened.Value is not { } state || before.Value is not { } reference || after.Value is not { } candidate)
        {
            return Fail<AgentEvaluationResult>(opened.Error ?? before.Error ?? after.Error ?? AgentErrorCode.StateCorrupt);
        }

        if (reference.Changes.BaseRevisionId != candidate.Changes.BaseRevisionId)
        {
            return Fail<AgentEvaluationResult>(AgentErrorCode.RevisionNotComparable, "Previews have different base revisions.");
        }

        if (state.RunSpec.Constraints.RequiredPackages.Any(package => package.RequiresSpellbookEvidence)
            && (reference.Candidate.PackageEvidence is not { } left || candidate.Candidate.PackageEvidence is not { } right
                || AgentEvaluationEvidence.Compare(left, right) is not null))
        {
            return Fail<AgentEvaluationResult>(AgentErrorCode.RevisionNotComparable,
                "Previews lack compatible evidence for the required packages.");
        }

        reference = reference with
        {
            Baseline = MergeGoalEvidence(state, reference.Baseline),
            Candidate = MergeGoalEvidence(state, reference.Candidate)
        };
        candidate = candidate with
        {
            Baseline = MergeGoalEvidence(state, candidate.Baseline),
            Candidate = MergeGoalEvidence(state, candidate.Candidate)
        };
        var request = EvaluationRequest(state, reference.Candidate, candidate.Candidate);
        var referenceResult = AgentEvaluationPolicy.Evaluate(request with
        {
            Baseline = reference.Baseline,
            Candidate = reference.Candidate
        });
        var candidateResult = AgentEvaluationPolicy.Evaluate(request with
        {
            Baseline = candidate.Baseline
        });
        var result = AgentEvaluationPolicy.Evaluate(request, candidate.Baseline);
        if (result.Goals.Any(goal => goal.Status == AgentGoalEvaluationStatus.Unknown)
            || result.Gates.Concat(referenceResult.Gates).Concat(candidateResult.Gates)
                .Any(gate => gate.Status is AgentEvaluationGateStatus.Failed or AgentEvaluationGateStatus.Unknown))
        {
            return Fail<AgentEvaluationResult>(AgentErrorCode.RevisionNotComparable,
                "At least one preview lacks compatible evidence or fails a shared comparison gate.");
        }

        return AgentRunStoreResult<AgentEvaluationResult>.Success(result);
    }

    /// <summary>Applies the current stored evaluation of a preview using its exact base.</summary>
    public AgentRunStoreResult<AgentRunState> Apply(string runId, string previewId, string? expectedPreviewHash = null) =>
        _store.DecideRevisionPreview(runId, previewId, RefreshDecisionPreview, expectedPreviewHash: expectedPreviewHash);

    private AgentRevisionPreview RefreshDecisionPreview(AgentRunState state, AgentRevisionPreview preview) =>
        RefreshPreview(state, preview, preferStoredJudgments: state.RunSpec.Mode == AgentMode.Build);

    /// <summary>Records a preview rejection and its supporting evidence without advancing the deck.</summary>
    public AgentRunStoreResult<AgentRunState> Reject(string runId, string previewId, string rationale,
        string? expectedPreviewHash = null) =>
        _store.DecideRevisionPreview(runId, previewId, rationale: rationale, expectedPreviewHash: expectedPreviewHash);

    /// <summary>Builds the run outcome using current evidence for an unfinished Build run.</summary>
    public AgentRunStoreResult<AgentRunOutcome> BuildOutcome(string runId, AgentComboInventory? inventory = null) =>
        _store.BuildOutcome(runId, inventory, EvaluateBuildDeck);

    internal Action? BeforeFinishFinalization { get; set; }

    /// <summary>Finalizes the most recent eligible revision in the active ancestry.</summary>
    public AgentRunStoreResult<AgentRunFinalization> Finish(string runId)
    {
        var opened = _store.Open(runId);
        if (opened.Value is not { } state)
        {
            return Fail<AgentRunFinalization>(opened.Error!.Value, opened.Diagnostic);
        }
        if (state.RunSpec.Mode == AgentMode.Analyze)
        {
            return Fail<AgentRunFinalization>(AgentErrorCode.AnalyzeOperationUnavailable);
        }
        if (state.Finalization is { } finalized)
        {
            return AgentRunStoreResult<AgentRunFinalization>.Success(finalized);
        }

        if (state.RunSpec.Mode == AgentMode.Build)
        {
            return FinishBuild(runId, state);
        }

        AgentEvaluationResult? currentEvaluation = null;
        for (Guid? id = state.CurrentRevisionId; id is { } revisionId;)
        {
            var read = _store.ReadFinishCandidate(runId, revisionId);
            if (read.Error is { } error)
            {
                return Fail<AgentRunFinalization>(error, read.Diagnostic);
            }

            var (revision, recorded, packages) = read.Value;
            var isCurrent = revisionId == state.CurrentRevisionId;
            var evidence = recorded is { } applied
                ? CallerEvidenceFrom(applied.Candidate) with { Packages = packages }
                : new AgentRevisionEvidence { Packages = packages };
            var eligibleForEvaluation = packages is not null || revision.BaseRevisionId is null || recorded is not null;
            if (isCurrent || eligibleForEvaluation)
            {
                var eligibility = AssessEligibility(state, revision, evidence);
                if (isCurrent && eligibility.Revision.Validation.Feasibility is { Conflicts.Count: > 0 } feasibility)
                {
                    return Fail<AgentRunFinalization>(AgentErrorCode.BlockedInfeasible, feasibility.DescribeConflicts());
                }

                if (!eligibleForEvaluation)
                {
                    id = revision.BaseRevisionId;
                    continue;
                }

                var result = eligibility.Evaluation;
                currentEvaluation ??= result;
                if (recorded?.Evaluation is { Decision: AgentEvaluationDecision.Accepted } accepted
                    && eligibility.Status == AgentRevisionEligibilityStatus.Eligible
                    && result.Goals.All(goal => goal.Status != AgentGoalEvaluationStatus.Unknown))
                {
                    // Why: Final validation checks the selected deck, while relative goals need the recorded comparison.
                    var final = accepted with
                    {
                        Gates = result.Gates,
                        Goals = accepted.Goals.Select(goal => goal.Goal.Kind == AgentGoalKind.RequiredPackage
                            ? goal with { EvidenceIds = result.Goals.Single(assessed => assessed.GoalIndex == goal.GoalIndex).EvidenceIds }
                            : goal).ToArray(),
                        Reason = "The selected revision passed final validation and has an accepted comparative evaluation."
                    };
                    BeforeFinishFinalization?.Invoke();
                    return _store.FinishRevision(runId, revisionId, state.CurrentRevisionId, final, packages?.EvidenceId);
                }

                if (result.StoppingReason == AgentEvaluationStoppingReason.AlreadySatisfied)
                {
                    BeforeFinishFinalization?.Invoke();
                    return _store.FinishRevision(runId, revisionId, state.CurrentRevisionId, result, packages?.EvidenceId);
                }
            }
            id = revision.BaseRevisionId;
        }

        var reason = currentEvaluation?.Gates.FirstOrDefault(gate => gate.ErrorCode == AgentErrorCode.GameChangerCapUnknown);
        return reason is not null
            ? Fail<AgentRunFinalization>(AgentErrorCode.GameChangerCapUnknown, reason.Reason)
            : Fail<AgentRunFinalization>(AgentErrorCode.NoEligibleRevision, currentEvaluation?.Reason);
    }

    private AgentRunStoreResult<AgentRunFinalization> FinishBuild(string runId, AgentRunState state)
    {
        var id = state.CurrentRevisionId;
        var read = _store.ReadRevision(runId, id);
        var applied = _store.ReadAppliedPreview(runId, id);
        if (read.Value is not { } revision || applied.Error is not null)
        {
            return Fail<AgentRunFinalization>(read.Error ?? applied.Error ?? AgentErrorCode.StateCorrupt);
        }

        var complete = AgentRunStore.IsDeckComplete(revision.Entries);
        var evaluation = EvaluateBuildDeck(state, revision, applied.Value, complete);
        // Why: Only the current applied deck can complete a construction run.
        if (applied.Value is not null && evaluation.StoppingReason == AgentEvaluationStoppingReason.AlreadySatisfied)
        {
            return _store.FinishRevision(runId, id, id, evaluation with
            {
                StoppingReason = AgentEvaluationStoppingReason.Satisfied,
                Reason = "The applied deck meets the sealed final requirements."
            }, applied.Value.Candidate.PackageEvidence?.EvidenceId);
        }

        var unknownGates = evaluation.Gates.Where(gate => gate.Status == AgentEvaluationGateStatus.Unknown).ToArray();
        var unknowns = unknownGates.Select(gate => gate.Reason)
            .Concat(evaluation.Goals.Where(goal => goal.Status == AgentGoalEvaluationStatus.Unknown)
                .Select(goal => $"Goal {goal.GoalIndex}: {goal.Reason}")).ToArray();
        var diagnostic = unknowns.Length > 0 ? string.Join(" ", unknowns) : evaluation.Reason;

        // Why: A complete deck's failure message must preserve exhaustion and explain its ineligibility.
        if (_store.GetOutcomeBudgetError(state) is { } exhausted)
        {
            return Fail<AgentRunFinalization>(exhausted, complete ? $"{exhausted}. {diagnostic}" : null);
        }

        return unknowns.Length > 0
            ? Fail<AgentRunFinalization>(unknownGates.FirstOrDefault()?.ErrorCode ?? AgentErrorCode.RevisionEvidenceMissing,
                diagnostic)
            : Fail<AgentRunFinalization>(AgentErrorCode.NoEligibleRevision, diagnostic);
    }

    private AgentEvaluationResult EvaluateBuildDeck(
        AgentRunState state, AgentDeckRevision revision, AgentRevisionPreview? applied, bool complete)
    {
        // Why: The latest recorded judgments take precedence over the applied preview's caller evidence.
        var evidence = applied is not null
            ? WithoutCallerGoalsWithStoredJudgments(state, revision.RevisionId, CallerEvidenceFrom(applied.Candidate))
            : null;
        var assessed = AssessRevision(state, revision, evidence, final: complete);
        return AgentEvaluationPolicy.Evaluate(EvaluationRequest(state, assessed, final: complete));
    }

    internal AgentRevisionEligibility AssessEligibility(
        AgentRunState state, AgentDeckRevision revision, AgentRevisionEvidence? evidence)
    {
        var assessed = AssessRevision(state, revision, evidence, final: true);
        var evaluation = AgentEvaluationPolicy.Evaluate(EvaluationRequest(state, assessed, final: true));
        var violations = evaluation.Gates.Where(gate => gate.Status == AgentEvaluationGateStatus.Failed).ToArray();
        var unknowns = evaluation.Gates.Where(gate => gate.Status == AgentEvaluationGateStatus.Unknown).ToArray();
        var status = violations.Length > 0 ? AgentRevisionEligibilityStatus.Failed
            : unknowns.Length > 0 ? AgentRevisionEligibilityStatus.Unknown
            : AgentRevisionEligibilityStatus.Eligible;
        return new AgentRevisionEligibility(status, assessed, evaluation, violations, unknowns);
    }

    internal static AgentErrorCode? EvaluationRejection(AgentEvaluationResult evaluation, bool requireProgress = true)
    {
        var failed = evaluation.Gates.FirstOrDefault(gate => gate.Status == AgentEvaluationGateStatus.Failed);
        if (failed is not null)
        {
            return failed.ErrorCode ?? AgentErrorCode.RevisionRejected;
        }

        var unknown = evaluation.Gates.FirstOrDefault(gate => gate.Status == AgentEvaluationGateStatus.Unknown);
        if (unknown is not null || evaluation.Goals.Any(goal => goal.Status == AgentGoalEvaluationStatus.Unknown))
        {
            return unknown?.ErrorCode ?? AgentErrorCode.RevisionEvidenceMissing;
        }

        return evaluation.Decision switch
        {
            AgentEvaluationDecision.Accepted => null,
            AgentEvaluationDecision.ExplorationOnly => requireProgress ? AgentErrorCode.RevisionExplorationOnly : null,
            _ => AgentErrorCode.RevisionRejected
        };
    }

    private AgentRevisionPreview AssessPreview(
        AgentRunState state, string id, AgentRevisionChangeSet changes, AgentDeckRevision baseRevision,
        AgentDeckRevision candidateRevision, AgentRevisionEvidence? baselineEvidence, AgentRevisionEvidence? candidateEvidence,
        AgentDeckValidationIssue? issue, AgentUntrustedText? rationale)
    {
        var baseline = AssessRevision(state, baseRevision, baselineEvidence);
        var final = state.RunSpec.Mode == AgentMode.Build
            && AgentRunStore.IsDeckComplete(candidateRevision.Entries);
        var candidate = AssessRevision(state, candidateRevision, candidateEvidence, final);
        if (issue is not null)
        {
            candidate = AddFailure(candidate, issue);
        }

        var (conformed, progress) = state.RunSpec.Mode == AgentMode.Build
            ? (candidate, false) : CheckConform(baseline, candidate);
        return new AgentRevisionPreview
        {
            Id = id,
            Changes = changes,
            Rationale = rationale,
            Baseline = baseline,
            Candidate = conformed,
            Evaluation = AgentEvaluationPolicy.Evaluate(EvaluationRequest(state, baseline, conformed, final) with
            {
                ConformProgress = progress
            })
        };
    }

    private AgentEvaluationRevision AssessRevision(
        AgentRunState state, AgentDeckRevision revision, AgentRevisionEvidence? evidence, bool final = false) =>
        MergeGoalEvidence(state, new AgentEvaluationRevision
        {
            Revision = revision,
            Validation = validator.ValidateRevision(state.RunSpec, revision.Entries, canonicalNames, requireComplete: final),
            GoalEvidence = evidence?.Goals ?? new Dictionary<int, AgentEvidence<AgentGoalObservation>>(),
            PackageEvidence = evidence?.Packages
        });

    private AgentEvaluationRequest EvaluationRequest(
        AgentRunState state, AgentEvaluationRevision baseline, AgentEvaluationRevision? candidate = null, bool final = false)
    {
        var now = _store.RevisionTime;
        return new AgentEvaluationRequest
        {
            Spec = state.RunSpec,
            Baseline = baseline,
            Candidate = candidate,
            IsFinal = final,
            EvidenceWindowStart = state.RunSpec.Authorization.Budget.StartedAt,
            EvidenceWindowEnd = now,
            EvaluatedAt = now,
            ChargedCost = state.GetChargedCost()
        };
    }

    private static AgentEvaluationRevision AddFailure(AgentEvaluationRevision revision, AgentDeckValidationIssue issue) =>
        revision with
        {
            Validation = revision.Validation with
            {
                Failures = [issue, .. revision.Validation.Failures],
                Status = AgentDeckValidationStatus.Fail
            }
        };

    private static (IReadOnlyList<AgentCardQuantity> Entries, AgentDeckValidationIssue? Issue) ChangeDeck(
        AgentRunSpec spec, IReadOnlyList<AgentCardQuantity> entries, AgentRevisionChangeSet changes)
    {
        (IReadOnlyList<AgentCardQuantity>, AgentDeckValidationIssue) Failure(AgentDeckValidationReason reason, string detail) =>
            (entries, new AgentDeckValidationIssue { Reason = reason, Detail = detail });

        var limits = spec.Authorization.BatchLimits;
        if (spec.IsRemovalsOnly() && (changes.Adds.Count > 0
            || changes.Removes.Any(card => !spec.Pool.OriginalEntries.Any(original =>
                original.CardId == card.CardId && original.Zone == card.Zone))))
        {
            return Failure(AgentDeckValidationReason.Pool, "This pool permits only removals of cards in the original sealed pool.");
        }

        var all = changes.Adds.Concat(changes.Removes).ToArray();
        if (all.Length == 0 || all.Any(card => card.CardId == Guid.Empty || card.Quantity <= 0 || !Enum.IsDefined(card.Zone))
            || all.Select(card => (card.CardId, card.Zone)).Distinct().Count() != all.Length
            || changes.Adds.Sum(card => (long)card.Quantity) > limits.Adds
            || changes.Removes.Sum(card => (long)card.Quantity) > limits.Removes)
        {
            return Failure(AgentDeckValidationReason.InvalidQuantity, "Change quantities must be positive, unique per card and zone, and within the sealed batch limits.");
        }

        if (entries.Any(card => card.Quantity <= 0) || entries.Select(card => card.CardId).Distinct().Count() != entries.Count)
        {
            return Failure(AgentDeckValidationReason.InvalidQuantity, "The base revision contains invalid or duplicate quantities.");
        }

        var quantities = entries.GroupBy(card => (card.CardId, card.Zone))
            .ToDictionary(group => group.Key, group => group.Sum(card => (long)card.Quantity));
        foreach (var card in changes.Removes)
        {
            var key = (card.CardId, card.Zone);
            var remaining = quantities.GetValueOrDefault(key) - card.Quantity;
            if (remaining < 0)
            {
                return Failure(AgentDeckValidationReason.InvalidQuantity, "A removal exceeds the quantity in the base revision.");
            }
            quantities[key] = remaining;
        }

        foreach (var card in changes.Adds)
        {
            var key = (card.CardId, card.Zone);
            var added = quantities.GetValueOrDefault(key) + card.Quantity;
            if (added > int.MaxValue)
            {
                return Failure(AgentDeckValidationReason.InvalidQuantity, "An addition exceeds the supported quantity range.");
            }
            quantities[key] = added;
        }

        return (Ordered(quantities.Where(entry => entry.Value > 0).Select(entry => new AgentCardQuantity
        {
            CardId = entry.Key.CardId,
            Zone = entry.Key.Zone,
            Quantity = (int)entry.Value
        })), null);
    }

    private static AgentCardQuantity[] Ordered(IEnumerable<AgentCardQuantity> cards) =>
        cards.OrderBy(card => card.CardId).ThenBy(card => card.Zone).ToArray();

    private static AgentRunStoreResult<T> Fail<T>(AgentErrorCode code, string? reason = null) =>
        AgentRunStoreResult<T>.Failure(code) with { Diagnostic = reason };
}
