using DeckFlow.Core.Agent;
using DeckFlow.Core.Modular;
using DeckFlow.Core.Normalization;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentRevisionTests
{
    private static readonly Guid Commander = Id(1);
    private static readonly Guid Land = Id(2);
    private static readonly Guid First = Id(3);
    private static readonly Guid Second = Id(4);
    private static readonly Guid Third = Id(5);
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Preview_CompetingSameBaseline_DedupesIdentical()
    {
        using var run = new Fixture(Deck(102, Card(First), Card(Second)), goals: [Castability()]);
        var first = run.Evaluate(run.Preview(removes: [Card(First), Card(Second)]), 40, 60);
        var duplicate = run.Preview(removes: [Card(Second), Card(First)]);
        var competing = run.Evaluate(run.Preview(removes: [Card(Land, 2)]), 40, 70, "other-snapshot");
        var comparison = run.Workflow.Compare(run.RunId, first.Id, competing.Id);

        Assert.Equal(first.Id, duplicate.Id);
        Assert.Equal(first.Candidate.Revision.RevisionId, duplicate.Candidate.Revision.RevisionId);
        Assert.Equal(first.Changes.BaseRevisionId, competing.Changes.BaseRevisionId);
        Assert.NotEqual(first.Id, competing.Id);
        Assert.Equal(2, run.State.RevisionPreviews.Count);
        Assert.Single(run.State.RevisionHashes);
        Assert.Equal(2, run.State.GetChargedCost().Proposals);
        Assert.Equal(AgentErrorCode.RevisionNotComparable, comparison.Error);
        Assert.Contains("compatible evidence", comparison.Diagnostic!);

        var comparable = run.Evaluate(competing, 40, 70);
        var ranked = Value(run.Workflow.Compare(run.RunId, first.Id, comparable.Id));
        Assert.Equal(AgentEvaluationDecision.Accepted, ranked.Decision);
        Assert.Contains(ranked.Goals, goal => goal.Status == AgentGoalEvaluationStatus.Improved);
        Assert.Equal(2, run.State.GetChargedCost().Proposals);

        var declined = Value(run.Workflow.Reject(run.RunId, first.Id, "The other preview has better measured progress."));
        var decision = Assert.Single(declined.Decisions);
        Assert.Equal(AgentOperation.Reject, decision.Operation);
        Assert.Equal("The other preview has better measured progress.", decision.Rationale);
        Assert.Single(decision.EvidenceHashes);
        Assert.Equal(run.Initial.RevisionId, declined.CurrentRevisionId);
    }

    [Fact]
    public void Apply_StalePreview_RefusesWithoutDecision()
    {
        using var run = new Fixture(Deck(102, Card(First), Card(Second)));
        var winner = run.Preview(removes: [Card(First)]);
        var stale = run.Preview(removes: [Card(Second)]);
        Assert.Equal(AgentEvaluationDecision.Accepted, winner.Evaluation.Decision);
        Assert.Equal(winner.Candidate.Revision.RevisionId, run.Apply(winner).CurrentRevisionId);

        var result = run.Workflow.Apply(run.RunId, stale.Id);
        Assert.Equal(AgentErrorCode.StaleRevision, result.Error);
        Assert.Equal("The preview's base is no longer the current revision.", result.Diagnostic);
        var decision = run.State.Decisions[^1];
        Assert.Single(run.State.Decisions);
        Assert.Equal(AgentOperation.Apply, decision.Operation);
        Assert.Equal(winner.Candidate.Revision.RevisionId, decision.RevisionId);
        Assert.Single(decision.EvidenceHashes);
        Assert.Equal(1, run.State.GetChargedCost().AcceptedRevisions);
    }

    [Fact]
    public void Apply_MissingEvidence_Rejects()
    {
        using var run = new Fixture(Deck(100, Card(First)), AgentMode.Tune, goals: [Castability()]);
        var preview = run.Preview(adds: [Card(Second)], removes: [Card(First)]);

        Assert.Equal(AgentEvaluationDecision.ExplorationOnly, preview.Evaluation.Decision);
        var blocked = run.Workflow.Apply(run.RunId, preview.Id);
        Assert.Equal(AgentErrorCode.RevisionEvidenceMissing, blocked.Error);
        Assert.Contains("Observation is missing", blocked.Diagnostic!);
        Assert.Equal(run.Initial.RevisionId, run.State.CurrentRevisionId);

        var evaluated = run.Evaluate(preview, 40, 60);
        Assert.Equal(AgentEvaluationDecision.Accepted, evaluated.Evaluation.Decision);
        Assert.Equal(AgentErrorCode.ProposalAlreadyDecided, run.Workflow.Apply(run.RunId, evaluated.Id).Error);
        Assert.Equal(AgentOperation.Reject, Assert.Single(run.State.Decisions).Operation);
        Assert.Equal(run.Initial.RevisionId, run.State.CurrentRevisionId);
        Assert.Equal(1, run.State.GetChargedCost().Proposals);
    }

    /// <summary>Evidence supplied before the only decision permits acceptance.</summary>
    [Fact]
    public void Apply_EvidenceSuppliedBeforeDecision_Applies()
    {
        using var run = new Fixture(Deck(100, Card(First)), AgentMode.Tune, goals: [Castability()]);
        var preview = run.Preview(adds: [Card(Second)], removes: [Card(First)]);
        var evaluated = run.Evaluate(preview, 40, 60);
        Assert.Equal(AgentEvaluationDecision.Accepted, evaluated.Evaluation.Decision);
        Assert.Equal(evaluated.Candidate.Revision.RevisionId, run.Apply(evaluated).CurrentRevisionId);
        var decision = run.State.Decisions[^1];
        Assert.Equal(AgentOperation.Apply, decision.Operation);
        Assert.Equal(evaluated.Evaluation.Reason, decision.Rationale);
        Assert.Single(decision.EvidenceHashes);
        Assert.Equal(1, run.State.GetChargedCost().Proposals);
    }

    [Fact]
    public void Apply_ProtectedPackageBroken_Rejects()
    {
        var constraints = new AgentConstraints
        {
            RequiredPackages = [new AgentRequiredPackage { Id = "protected", Cards = [Card(First)] }]
        };
        using var run = new Fixture(Deck(102, Card(First), Card(Second)), constraints: constraints);
        var broken = run.Preview(removes: [Card(First)]);
        AssertRejected(run, broken, AgentDeckValidationReason.RequiredPackage);
        Assert.Contains("protected", broken.Evaluation.Reason);

        var preserved = run.Preview(removes: [Card(Second)]);
        Assert.Equal(preserved.Candidate.Revision.RevisionId, run.Apply(preserved).CurrentRevisionId);
    }

    [Fact]
    public void Apply_TrimOutsidePool_Rejects()
    {
        using var run = new Fixture(Deck(101, Card(First)));
        var outside = run.Preview(adds: [Card(Third)], removes: [Card(First), Card(Land)]);
        AssertRejected(run, outside, AgentDeckValidationReason.Pool);
        Assert.Contains("original sealed pool", outside.Evaluation.Reason);

        var legal = run.Preview(removes: [Card(First)]);
        Assert.Equal(legal.Candidate.Revision.RevisionId, run.Apply(legal).CurrentRevisionId);
    }

    [Fact]
    public void Finish_LatestExploratoryCandidate_SelectsPriorEligible()
    {
        using var run = new Fixture(Deck(100, Card(First)), AgentMode.Tune, goals: [Castability() with { Floor = null }]);
        var prior = run.Evaluate(run.Preview(adds: [Card(Second)], removes: [Card(First)]), 40, 60);
        run.Apply(prior);
        var latest = run.Evaluate(run.Preview(adds: [Card(Third)], removes: [Card(Second)]), 60, 60);

        Assert.Equal(AgentEvaluationDecision.ExplorationOnly, latest.Evaluation.Decision);
        Assert.Contains("No measured improvement", latest.Evaluation.Reason);
        Assert.Equal(AgentErrorCode.RevisionExplorationOnly, run.Workflow.Apply(run.RunId, latest.Id).Error);
        var selected = Value(run.Workflow.Finish(run.RunId));
        Assert.Equal(prior.Candidate.Revision.RevisionId, selected.SelectedRevisionId);
        Assert.Equal(AgentOperation.Finish, run.State.Decisions[^1].Operation);
        Assert.Contains("accepted comparative evaluation", run.State.Decisions[^1].Rationale!);
        Assert.Equal(selected, Value(run.Workflow.Finish(run.RunId)));

        using var satisfied = new Fixture(Deck(100));
        Assert.Equal(satisfied.Initial.RevisionId, Value(satisfied.Workflow.Finish(satisfied.RunId)).SelectedRevisionId);
        Assert.Equal(0, satisfied.State.GetChargedCost().AcceptedRevisions);
    }

    [Fact]
    public void Rollback_DeadlineExpires_OnlyLocalRestore()
    {
        using var run = new Fixture(Deck(101, Card(First)), constraints: new AgentConstraints { GameChangerCap = 2 });
        var applied = run.Apply(run.Preview(removes: [Card(First)]));
        var charges = run.State.GetChargedCost();
        var catalogReads = run.LocalCatalogReads;
        run.Clock.UtcNow = applied.RunSpec.Authorization.Budget.Deadline;

        var expired = run.Workflow.Rollback(run.RunId, applied.CurrentRevisionId, run.Initial.RevisionId);
        Assert.Equal(AgentErrorCode.DeadlineExpired, expired.Error);
        Assert.Equal(catalogReads, run.LocalCatalogReads);
        Assert.Equal(applied.CurrentRevisionId, run.State.CurrentRevisionId);

        var restored = Value(run.Workflow.Rollback(run.RunId, applied.CurrentRevisionId, run.Initial.RevisionId,
            run.Authorize(run.Initial.RevisionId)));
        Assert.Equal(run.Initial.RevisionId, restored.Revision.RevisionId);
        Assert.Equal(run.Initial.DeckHash, restored.Revision.DeckHash);
        Assert.Equal(catalogReads + 1, run.LocalCatalogReads);
        Assert.Equal(charges, run.State.GetChargedCost());
        Assert.Empty(run.State.ObservationHealth);
        Assert.Equal(AgentOperation.Rollback, run.State.Decisions[^1].Operation);
        Assert.Contains("User authorization", run.State.Decisions[^1].Rationale!);
    }

    [Fact]
    public void Apply_ConformOffendingSet_OnlyShrinksVsParent()
    {
        using var run = new Fixture(Deck(103, Card(First), Card(Second, 2)),
            constraints: new AgentConstraints { ProhibitedCards = [First, Second] });
        var reduced = run.Preview(removes: [Card(First), Card(Second)]);
        Assert.Equal(AgentEvaluationDecision.Accepted, reduced.Evaluation.Decision);
        Assert.Contains("strictly reduces", reduced.Evaluation.Reason);
        var remaining = Assert.Single(reduced.Candidate.InheritedViolations);
        Assert.Equal(AgentDeckValidationReason.ProhibitedCard, remaining.Reason);
        Assert.Equal(Second, remaining.CardId!.Value);
        Assert.Equal(1L, remaining.ViolatingQuantity!.Value);
        Assert.Contains(reduced.Evaluation.Gates, gate => gate.Status == AgentEvaluationGateStatus.Diagnostic
            && gate.ValidationReason == AgentDeckValidationReason.ProhibitedCard);
        Assert.Equal(reduced.Candidate.Revision.RevisionId, run.Apply(reduced).CurrentRevisionId);

        var cleared = run.Preview(removes: [Card(Second)]);
        Assert.Empty(cleared.Candidate.InheritedViolations);
        Assert.Equal(cleared.Candidate.Revision.RevisionId, run.Apply(cleared).CurrentRevisionId);

        using var hard = new Fixture(Deck(103, Card(First), Card(Third)),
            constraints: new AgentConstraints { ProhibitedCards = [First] }, thirdIllegal: true);
        var stillInvalid = hard.Preview(removes: [Card(First)]);
        AssertRejected(hard, stillInvalid, AgentDeckValidationReason.Pool);
        Assert.Empty(stillInvalid.Candidate.InheritedViolations);
        Assert.Contains(stillInvalid.Evaluation.Gates, gate => gate.ValidationReason == AgentDeckValidationReason.BannedCard
            && gate.Status == AgentEvaluationGateStatus.Failed);
        Assert.Contains(stillInvalid.Evaluation.Gates, gate => gate.ValidationReason == AgentDeckValidationReason.ColorIdentity
            && gate.Status == AgentEvaluationGateStatus.Failed);

        var valid = hard.Preview(removes: [Card(First), Card(Third)]);
        Assert.Equal(valid.Candidate.Revision.RevisionId, hard.Apply(valid).CurrentRevisionId);
    }

    [Fact]
    public void Apply_ConformSwapOffender_Rejects()
    {
        using var run = new Fixture(Deck(100, Card(First), Card(Second)), AgentMode.Tune,
            constraints: new AgentConstraints { GameChangerCap = 1 });
        var swap = run.Preview(adds: [Card(Third)], removes: [Card(First)]);
        AssertRejected(run, swap, AgentDeckValidationReason.Conform);
        Assert.Contains($"new offender, {Third}", swap.Evaluation.Reason);

        var repair = run.Preview(adds: [Card(Land)], removes: [Card(First)]);
        Assert.Equal(AgentGameChangerCapStatus.Pass, repair.Candidate.Validation.GameChangerCap!.Status);
        Assert.Equal(repair.Candidate.Revision.RevisionId, run.Apply(repair).CurrentRevisionId);
    }

    [Fact]
    public void Apply_ConformRetainedOffenderQuantityIncrease_Rejects()
    {
        using var run = new Fixture(Deck(100, Card(First, 2), Card(Second, 3)), AgentMode.Tune);
        var increase = run.Preview(adds: [Card(First), Card(Land, 2)], removes: [Card(Second, 3)]);
        AssertRejected(run, increase, AgentDeckValidationReason.Conform);
        Assert.Contains($"increase the violating quantity of retained offender {First}", increase.Evaluation.Reason);

        var reduction = run.Preview(adds: [Card(Land, 4)], removes: [Card(First), Card(Second, 3)]);
        Assert.Equal(AgentEvaluationDecision.Accepted, reduction.Evaluation.Decision);
        Assert.Empty(reduction.Candidate.InheritedViolations);
        Assert.Equal(reduction.Candidate.Revision.RevisionId, run.Apply(reduction).CurrentRevisionId);

        using var retained = new Fixture(Deck(100, Card(First, 3)), AgentMode.Tune);
        var partial = retained.Preview(adds: [Card(Land)], removes: [Card(First)]);
        var violation = Assert.Single(partial.Candidate.InheritedViolations);
        Assert.Equal(AgentDeckValidationReason.CopyLimit, violation.Reason);
        Assert.Equal(1L, violation.ViolatingQuantity!.Value);
        Assert.Contains(partial.Evaluation.Gates, gate => gate.ValidationReason == AgentDeckValidationReason.CopyLimit
            && gate.Status == AgentEvaluationGateStatus.Diagnostic);
        Assert.Equal(partial.Candidate.Revision.RevisionId, retained.Apply(partial).CurrentRevisionId);
    }

    [Fact]
    public void Apply_ConformNoProgress_Rejects()
    {
        using var run = new Fixture(Deck(102, Card(First)), constraints: new AgentConstraints { ProhibitedCards = [First] });
        var stalled = run.Preview(removes: [Card(Land)]);
        AssertRejected(run, stalled, AgentDeckValidationReason.Conform);
        Assert.Contains("must strictly reduce", stalled.Evaluation.Reason);

        var repaired = run.Preview(removes: [Card(First)]);
        Assert.Equal(repaired.Candidate.Revision.RevisionId, run.Apply(repaired).CurrentRevisionId);
    }

    [Fact]
    public void Apply_ConformRecomputedAfterRollback_RefusesSecondApply()
    {
        using var run = new Fixture(Deck(102, Card(First)), constraints: new AgentConstraints { ProhibitedCards = [First] });
        var repaired = run.Preview(removes: [Card(First)]);
        var cleaned = run.Apply(repaired);
        Assert.Empty(repaired.Candidate.Validation.Failures);
        Value(run.Workflow.Rollback(run.RunId, cleaned.CurrentRevisionId, run.Initial.RevisionId, run.Authorize(run.Initial.RevisionId)));

        var stalled = run.Preview(removes: [Card(Land)]);
        AssertRejected(run, stalled, AgentDeckValidationReason.Conform);
        Assert.Contains("must strictly reduce", stalled.Evaluation.Reason);

        var retry = run.Preview(removes: [Card(First)]);
        Assert.Equal(repaired.Id, retry.Id);
        Assert.Empty(retry.Candidate.Validation.Failures);
        var decisionCount = run.State.Decisions.Count;
        Assert.Equal(AgentErrorCode.ProposalAlreadyDecided, run.Workflow.Apply(run.RunId, retry.Id).Error);
        Assert.Equal(run.Initial.RevisionId, run.State.CurrentRevisionId);
        Assert.Equal(decisionCount, run.State.Decisions.Count);
        Assert.Equal(2, run.State.GetChargedCost().Proposals);
    }

    [Fact]
    public void Apply_RestrictionCleared_LegalGameChangerMayReturn()
    {
        using var run = new Fixture(Deck(100, Card(First), Card(Second), Card(Third)), AgentMode.Tune,
            new AgentConstraints { GameChangerCap = 2 }, [Castability()]);
        var repaired = run.Evaluate(run.Preview(adds: [Card(Land, 2)], removes: [Card(First), Card(Second)]), 40, 60);
        Assert.Equal(AgentGameChangerCapStatus.Pass, repaired.Candidate.Validation.GameChangerCap!.Status);
        run.Apply(repaired);

        var returned = run.Evaluate(run.Preview(adds: [Card(First)], removes: [Card(Land)]), 60, 70);
        Assert.Equal(AgentGameChangerCapStatus.Pass, returned.Candidate.Validation.GameChangerCap!.Status);
        Assert.Equal(2L, returned.Candidate.Validation.GameChangerCap.GameChangerQuantity!.Value);
        Assert.Empty(returned.Candidate.InheritedViolations);
        Assert.Equal(AgentEvaluationDecision.Accepted, returned.Evaluation.Decision);
        Assert.Equal(returned.Candidate.Revision.RevisionId, run.Apply(returned).CurrentRevisionId);

        var over = run.Evaluate(run.Preview(adds: [Card(Second)], removes: [Card(Land)]), 70, 80);
        AssertRejected(run, over, AgentDeckValidationReason.GameChangerCap);
        Assert.Empty(over.Candidate.InheritedViolations);
    }

    [Fact]
    public void Apply_TrimRemovalsOnly_RemovedCardNotReaddable()
    {
        using var run = new Fixture(Deck(102, Card(First)));
        var removed = run.Preview(removes: [Card(First)]);
        run.Apply(removed);
        var readded = run.Preview(adds: [Card(First)], removes: [Card(Land, 2)]);
        AssertRejected(run, readded, AgentDeckValidationReason.Pool);
        Assert.Contains("permits only removals", readded.Evaluation.Reason);

        var final = run.Preview(removes: [Card(Land)]);
        Assert.Equal(final.Candidate.Revision.RevisionId, run.Apply(final).CurrentRevisionId);
        Assert.DoesNotContain(final.Candidate.Revision.Entries, card => card.CardId == First);
    }

    [Fact]
    public void Rollback_UserAuthorized_ExemptButViolationsReported()
    {
        using var run = new Fixture(Deck(100, Card(First, 2)), AgentMode.Tune,
            new AgentConstraints { ProhibitedCards = [First] });
        var fixedDeck = run.Apply(run.Preview(adds: [Card(Land, 2)], removes: [Card(First, 2)]));
        var charges = run.State.GetChargedCost();
        var wrongRun = run.Authorize(run.Initial.RevisionId) with { RunId = Id(99) };
        var unauthorized = run.Workflow.Rollback(run.RunId, fixedDeck.CurrentRevisionId, run.Initial.RevisionId, wrongRun);
        Assert.Equal(AgentErrorCode.UserAuthorizationRequired, unauthorized.Error);
        Assert.Equal(fixedDeck.CurrentRevisionId, run.State.CurrentRevisionId);

        var restored = Value(run.Workflow.Rollback(run.RunId, fixedDeck.CurrentRevisionId, run.Initial.RevisionId,
            run.Authorize(run.Initial.RevisionId)));
        Assert.Equal(run.Initial.RevisionId, restored.Revision.RevisionId);
        Assert.Equal(run.Initial.Entries.ToArray(), restored.Revision.Entries.ToArray());
        Assert.Equal(AgentEvaluationDecision.Rejected, restored.Evaluation.Decision);
        Assert.Contains(restored.Evaluation.Gates, gate => gate.ValidationReason == AgentDeckValidationReason.CopyLimit
            && gate.Status == AgentEvaluationGateStatus.Failed);
        Assert.Contains(restored.Evaluation.Gates, gate => gate.ValidationReason == AgentDeckValidationReason.ProhibitedCard
            && gate.Status == AgentEvaluationGateStatus.Failed);
        Assert.Equal(charges, run.State.GetChargedCost());
        Assert.Single(run.State.Decisions[^1].EvidenceHashes);
    }

    [Fact]
    public void Rollback_ModelInvoked_ConformCheckedAndCharged()
    {
        var constraints = new AgentConstraints { ProhibitedCards = [First, Second] };
        using var run = new Fixture(Deck(100, Card(First)), AgentMode.Tune, constraints);
        run.SeedChild(Deck(100, Card(Second)));
        var before = run.State.GetChargedCost();
        var failed = run.Workflow.Rollback(run.RunId, run.State.CurrentRevisionId, run.Initial.RevisionId);
        Assert.Equal(AgentErrorCode.RevisionRejected, failed.Error);
        Assert.Contains($"new offender, {First}", failed.Diagnostic!);
        Assert.Equal(before.Proposals + 1, run.State.GetChargedCost().Proposals);
        Assert.Equal(before.AcceptedRevisions, run.State.GetChargedCost().AcceptedRevisions);
        Assert.Equal(AgentReservationStatus.Failed, run.State.Reservations[^1].Status);
        Assert.Equal(AgentOperation.Reject, run.State.Decisions[^1].Operation);

        using var reparable = new Fixture(Deck(100), AgentMode.Tune, constraints);
        reparable.SeedChild(Deck(100, Card(First)));
        var baselineCharges = reparable.State.GetChargedCost();
        var repaired = Value(reparable.Workflow.Rollback(reparable.RunId, reparable.State.CurrentRevisionId, reparable.Initial.RevisionId));
        Assert.Equal(reparable.Initial.RevisionId, repaired.Revision.RevisionId);
        Assert.Contains("strictly reduces", repaired.Evaluation.Reason);
        Assert.Equal(baselineCharges.Proposals + 1, reparable.State.GetChargedCost().Proposals);
        Assert.Equal(baselineCharges.AcceptedRevisions, reparable.State.GetChargedCost().AcceptedRevisions);
        Assert.Equal(AgentReservationStatus.Succeeded, reparable.State.Reservations[^1].Status);
    }

    [Fact]
    public void Finish_InheritedViolationRemaining_Rejects()
    {
        using var run = new Fixture(Deck(100, Card(First, 2)), AgentMode.Tune,
            constraints: new AgentConstraints { ProhibitedCards = [First] });
        var partial = run.Preview(adds: [Card(Land)], removes: [Card(First)]);
        Assert.Equal(AgentEvaluationDecision.Accepted, partial.Evaluation.Decision);
        Assert.Equal(AgentDeckValidationReason.ProhibitedCard, Assert.Single(partial.Candidate.InheritedViolations).Reason);
        run.Apply(partial);

        var blocked = run.Workflow.Finish(run.RunId);
        Assert.Equal(AgentErrorCode.NoEligibleRevision, blocked.Error);
        Assert.Contains(nameof(AgentDeckValidationReason.ProhibitedCard), blocked.Diagnostic!);
        Assert.Null(run.State.Finalization);

        var complete = run.Preview(adds: [Card(Land)], removes: [Card(First)]);
        run.Apply(complete);
        Assert.Equal(complete.Candidate.Revision.RevisionId, Value(run.Workflow.Finish(run.RunId)).SelectedRevisionId);
    }

    [Fact]
    public void Finish_UnknownGameChangerCap_Blocked()
    {
        using var run = new Fixture(Deck(100), constraints: new AgentConstraints { GameChangerCap = 1 });
        run.CatalogAvailable = false;
        var blocked = run.Workflow.Finish(run.RunId);
        Assert.Equal(AgentErrorCode.GameChangerCapUnknown, blocked.Error);
        Assert.Contains("catalog", blocked.Diagnostic!, StringComparison.OrdinalIgnoreCase);
        Assert.Null(run.State.Finalization);

        run.CatalogAvailable = true;
        Assert.Equal(run.Initial.RevisionId, Value(run.Workflow.Finish(run.RunId)).SelectedRevisionId);
        Assert.Equal(0, run.State.GetChargedCost().AcceptedRevisions);
    }

    private static void AssertRejected(Fixture run, AgentRevisionPreview preview, AgentDeckValidationReason reason)
    {
        Assert.Equal(AgentEvaluationDecision.Rejected, preview.Evaluation.Decision);
        Assert.Contains(preview.Evaluation.Gates, gate =>
            gate.Status == AgentEvaluationGateStatus.Failed && gate.ValidationReason == reason);
        var prior = run.State.CurrentRevisionId;
        var result = run.Workflow.Apply(run.RunId, preview.Id);
        Assert.Equal(AgentErrorCode.RevisionRejected, result.Error);
        Assert.Equal(prior, run.State.CurrentRevisionId);
        Assert.Equal(AgentOperation.Reject, run.State.Decisions[^1].Operation);
    }

    private static T Value<T>(AgentRunStoreResult<T> result) where T : class
    {
        Assert.Null(result.Error);
        return Assert.IsType<T>(result.Value);
    }

    private static Guid Id(int value) => new(value, 0, 0, new byte[8]);

    private static AgentGoal Castability() => new()
    {
        Kind = AgentGoalKind.Castability,
        Unit = AgentGoalUnit.PercentagePoints,
        Floor = 50
    };

    private static AgentCardQuantity Card(Guid id, int quantity = 1, AgentZone zone = AgentZone.MainDeck) =>
        new() { CardId = id, Quantity = quantity, Zone = zone };

    private static AgentCardQuantity[] Deck(int count, params AgentCardQuantity[] others) =>
        [Card(AgentRevisionTests.Commander, zone: AgentZone.CommandZone), Card(Land, count - 1 - others.Sum(card => card.Quantity)), .. others];

    private static AgentRevisionEvidence Evidence(AgentDeckRevision revision, decimal value, string fingerprint) => new()
    {
        Goals = new Dictionary<int, AgentEvidence<AgentGoalObservation>>
        {
            [0] = new()
            {
                EvidenceId = revision.RevisionId,
                Tool = "fixture",
                Provider = AgentProvider.Local,
                DeckRevisionId = revision.RevisionId,
                IntentRevisionId = revision.IntentRevisionId,
                ParameterHash = "fixture-parameters",
                ObservedAt = Now,
                Fingerprint = new AgentSourceFingerprint { Source = "fixture", LocalContentHash = fingerprint },
                Status = AgentEvidenceStatus.Available,
                Freshness = AgentEvidenceFreshness.Fresh,
                Completeness = AgentEvidenceCompleteness.Complete,
                Result = new AgentGoalObservation { Value = value }
            }
        }
    };

    private sealed class Fixture : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("deckflow-revisions-").FullName;
        private readonly AgentRunStore _store;
        private static readonly DateOnly EffectiveDate = new(2026, 12, 12);
        private static readonly AgentGameChangerList GameChangers =
            AgentGameChangerList.TryCreate(EffectiveDate, ["Fixture First", "Fixture Second", "Fixture Third"])!;

        internal Fixture(AgentCardQuantity[] entries, AgentMode mode = AgentMode.Trim,
            AgentConstraints? constraints = null, IReadOnlyList<AgentGoal>? goals = null, bool thirdIllegal = false)
        {
            var runId = Id(10);
            RunId = runId.ToString("D");
            Initial = new AgentDeckRevision { RevisionId = Id(11), IntentRevisionId = Id(12), DeckHash = "fixture", Entries = entries, CreatedAt = Now };
            var spec = new AgentRunSpec
            {
                RunId = runId,
                InitialDeckHash = Initial.DeckHash,
                Mode = mode,
                Commanders = [new AgentCommanderSlot { CardId = AgentRevisionTests.Commander, Slot = 1 }],
                Pool = new AgentPoolSeal
                {
                    Mode = mode == AgentMode.Trim ? AgentPoolMode.OriginalOnly : AgentPoolMode.AllLegal,
                    OriginalEntries = entries,
                    Entries = thirdIllegal ? entries.Where(card => card.CardId != Third).ToArray() : entries,
                    RemovalsOnly = mode == AgentMode.Trim,
                    ExplicitUserApproval = mode != AgentMode.Trim
                },
                ToolSettings = new AgentToolSettings
                {
                    GameChangerCatalogEffectiveDate = "2026-12-12",
                    GameChangerCatalogSha256 = GameChangers.Sha256
                },
                Goals = goals ?? [],
                Constraints = constraints ?? new AgentConstraints(),
                Authorization = new AgentRunAuthorization
                {
                    AuthorizedBy = AgentAuthority.User,
                    RunFamilyId = runId,
                    InputHash = Initial.DeckHash,
                    Mode = mode,
                    Budget = new AgentBudgetSeal
                    {
                        StartedAt = Now.AddMinutes(-1),
                        Deadline = Now.AddMinutes(9),
                        Limits = new AgentBudget { Observations = 10, Proposals = 12, AcceptedRevisions = 6, Duration = TimeSpan.FromMinutes(10) }
                    },
                    BatchLimits = new AgentBatchLimits { Adds = mode == AgentMode.Trim ? 0 : 5, Removes = 15 }
                }
            };
            _store = new AgentRunStore(_root, new Probe(), Clock);
            Value(_store.Create(spec, Initial));
            var facts = new Facts(thirdIllegal);
            Workflow = new AgentRevisionWorkflow(_store, new AgentDeckValidator(facts, facts, ReadLocalCatalog), new Dictionary<Guid, string>
            {
                [AgentRevisionTests.Commander] = "Fixture Commander",
                [Land] = "Island",
                [First] = "Fixture First",
                [Second] = "Fixture Second",
                [Third] = "Fixture Third"
            });
        }

        internal string RunId { get; init; }
        internal AgentDeckRevision Initial { get; init; }
        internal AgentRevisionWorkflow Workflow { get; init; }
        internal FixedClock Clock { get; init; } = new();
        internal AgentRunState State => Value(_store.Open(RunId));
        internal bool CatalogAvailable { get; set; } = true;
        internal int LocalCatalogReads { get; private set; }

        internal AgentRollbackAuthorization Authorize(Guid target) => new()
        {
            AuthorizedBy = AgentAuthority.User,
            RunId = Guid.Parse(RunId),
            TargetRevisionId = target
        };

        internal void SeedChild(IReadOnlyList<AgentCardQuantity> cards) =>
            Value(_store.Apply(RunId, Initial.RevisionId, Initial with
            {
                RevisionId = Id(20),
                BaseRevisionId = Initial.RevisionId,
                DeckHash = "fixture-child",
                Entries = cards
            }));

        private AgentGameChangerList? ReadLocalCatalog()
        {
            LocalCatalogReads++;
            return CatalogAvailable ? GameChangers : null;
        }

        internal AgentRevisionPreview Preview(IReadOnlyList<AgentCardQuantity>? adds = null, IReadOnlyList<AgentCardQuantity>? removes = null) =>
            Value(Workflow.Preview(RunId, new AgentRevisionChangeSet { BaseRevisionId = State.CurrentRevisionId, Adds = adds ?? [], Removes = removes ?? [] }));

        internal AgentRevisionPreview Evaluate(AgentRevisionPreview preview, decimal before, decimal after, string fingerprint = "snapshot") =>
            Value(Workflow.Evaluate(RunId, preview.Id, Evidence(preview.Baseline.Revision, before, fingerprint),
                Evidence(preview.Candidate.Revision, after, fingerprint)));

        internal AgentRunState Apply(AgentRevisionPreview preview) => Value(Workflow.Apply(RunId, preview.Id));

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }

    private sealed class Probe : IAgentRunRootProbe
    {
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }

    private sealed class FixedClock : TimeProvider
    {
        internal DateTimeOffset UtcNow { get; set; } = Now;

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    private sealed class Facts(bool thirdIllegal) : IAgentCommanderFacts, IModularCardLegalityCatalog
    {
        public AgentCommanderFacts? GetFacts(Guid cardId) => cardId == AgentRevisionTests.Commander
            ? new AgentCommanderFacts { TypeLine = "Legendary Creature — Human", OracleText = "", Keywords = [], FaceTexts = [] }
            : null;

        public ModularCardLegalityFacts GetFacts(string normalizedCardName)
        {
            var illegal = thirdIllegal && normalizedCardName == CardNormalizer.Normalize("Fixture Third");
            return new ModularCardLegalityFacts
            {
                ColorIdentity = illegal ? ["R"] : ["U"],
                IsBanned = illegal,
                IsSingletonExempt = normalizedCardName == CardNormalizer.Normalize("Island")
            };
        }
    }

    [Fact]
    public void Validate_LockedOrRequiredOffender_BlockedInfeasible()
    {
        using var locked = new Fixture(Deck(102, Card(Third)), thirdIllegal: true,
            constraints: new AgentConstraints { LockedCards = [Card(Third)] });
        var lockedPreview = locked.Preview(removes: [Card(Land)]);
        var lockedFeasibility = AssertFeasibility(lockedPreview, blocked: true, mandatory: 1, excess: 0);
        var lockedConflict = Assert.Single(lockedFeasibility.Conflicts);
        Assert.Equal(AgentDeckValidationReason.LockedQuantity, lockedConflict.Reason);
        Assert.Equal(Third, lockedConflict.CardId);
        Assert.Contains(nameof(AgentDeckValidationReason.BannedCard), lockedConflict.Detail);
        var apply = locked.Workflow.Apply(locked.RunId, lockedPreview.Id);
        Assert.Equal(AgentErrorCode.BlockedInfeasible, apply.Error);
        Assert.Equal(locked.Initial.RevisionId, locked.State.CurrentRevisionId);

        using var packaged = new Fixture(Deck(102, Card(Third)), thirdIllegal: true,
            constraints: new AgentConstraints
            {
                RequiredPackages = [new AgentRequiredPackage { Id = "banned-package", Cards = [Card(Third)] }]
            });
        var packagedFeasibility = AssertFeasibility(packaged.Preview(removes: [Card(Land)]),
            blocked: true, mandatory: 1, excess: 0);
        var packageConflict = Assert.Single(packagedFeasibility.Conflicts);
        Assert.Equal(AgentDeckValidationReason.RequiredPackage, packageConflict.Reason);
        Assert.Contains(nameof(AgentDeckValidationReason.BannedCard), packageConflict.Detail);

        var protectedCards = new AgentConstraints
        {
            LockedCards = [Card(First)],
            RequiredPackages = [new AgentRequiredPackage { Id = "protected", Cards = [Card(First), Card(Second)] }],
            GameChangerCap = 1
        };
        using var capped = new Fixture(Deck(102, Card(First), Card(Second)), constraints: protectedCards);
        var cappedPreview = capped.Preview(removes: [Card(Land)]);
        var cappedFeasibility = AssertFeasibility(cappedPreview, blocked: true, mandatory: 0, excess: 1);
        var capConflict = Assert.Single(cappedFeasibility.Conflicts);
        Assert.Equal(AgentDeckValidationReason.RequiredGameChangersExceedCap, capConflict.Reason);
        Assert.Contains(nameof(AgentDeckValidationReason.GameChangerCap), capConflict.Detail);
        Assert.Contains("protect 2 Game Changers", capConflict.Detail);

        using var atCap = new Fixture(Deck(102, Card(First), Card(Second)),
            constraints: protectedCards with { GameChangerCap = 2 });
        AssertFeasibility(atCap.Preview(removes: [Card(Land)]), blocked: false, mandatory: 0, excess: 0);
    }

    [Fact]
    public void Validate_PoolAndLocksCannotReach100_BlockedInfeasible()
    {
        using var locked = new Fixture(Deck(102), constraints: new AgentConstraints { LockedCards = [Card(Land, 101)] });
        var lockedFeasibility = AssertFeasibility(locked.Preview(removes: [Card(Land)]), blocked: true, mandatory: 0, excess: 0);
        var lockConflict = Assert.Single(lockedFeasibility.Conflicts);
        Assert.Equal(AgentDeckValidationReason.LockedQuantity, lockConflict.Reason);
        Assert.Contains("101 cards", lockConflict.Detail);

        using var shortPool = new Fixture(Deck(99));
        var poolFeasibility = AssertFeasibility(shortPool.Preview(removes: [Card(Land)]), blocked: true, mandatory: 0, excess: 0);
        var poolConflict = Assert.Single(poolFeasibility.Conflicts, issue => issue.Reason == AgentDeckValidationReason.Pool);
        Assert.Contains("permit 99 cards", poolConflict.Detail);
    }

    [Fact]
    public void Validate_RemovalsOnlyTrimBannedAt100_BlockedInfeasible()
    {
        using var run = new Fixture(Deck(101, Card(Third)), thirdIllegal: true);
        run.SeedChild(Deck(100, Card(Third)));
        var preview = run.Preview(removes: [Card(Third)]);
        var feasibility = AssertFeasibility(preview, blocked: true, mandatory: 1, excess: 0);
        var conflict = Assert.Single(feasibility.Conflicts);
        Assert.Equal(AgentDeckValidationReason.CardCount, conflict.Reason);
        Assert.Contains(nameof(AgentDeckValidationReason.BannedCard), conflict.Detail);
        Assert.Contains("at most 99 cards", conflict.Detail);
    }

    [Fact]
    public void Validate_FeasibleMultiStep_NotProvenInfeasibleContinues()
    {
        using var run = new Fixture(Deck(103, Card(First, 2)),
            constraints: new AgentConstraints { ProhibitedCards = [First], GameChangerCap = 2 });
        var first = run.Preview(removes: [Card(First)]);
        AssertFeasibility(first, blocked: false, mandatory: 2, excess: 0);
        Assert.Equal(AgentEvaluationDecision.Accepted, first.Evaluation.Decision);
        Assert.Equal(1L, Assert.IsType<AgentRevisionFeasibility>(first.Candidate.Validation.Feasibility).MinimumRequiredRemovals);
        run.Apply(first);

        var second = run.Preview(removes: [Card(First)]);
        AssertFeasibility(second, blocked: false, mandatory: 1, excess: 0);
        run.Apply(second);

        var third = run.Preview(removes: [Card(Land)]);
        AssertFeasibility(third, blocked: false, mandatory: 0, excess: 0);
        var state = run.Apply(third);
        Assert.Equal(state.CurrentRevisionId, Value(run.Workflow.Finish(run.RunId)).SelectedRevisionId);
    }

    [Fact]
    public void Validate_ExcessGameChangerRemovable_NotProvenInfeasibleReaches100()
    {
        using var run = new Fixture(Deck(101, Card(First), Card(Second)),
            constraints: new AgentConstraints { LockedCards = [Card(First)], GameChangerCap = 1 });
        var preview = run.Preview(removes: [Card(Second)]);
        AssertFeasibility(preview, blocked: false, mandatory: 0, excess: 1);
        Assert.Equal(100L, preview.Candidate.Validation.TotalCardCount);
        Assert.Empty(preview.Candidate.Validation.Failures);
        Assert.Equal(AgentGameChangerCapStatus.Pass, Assert.IsType<AgentGameChangerCapResult>(preview.Candidate.Validation.GameChangerCap).Status);
        var state = run.Apply(preview);
        Assert.Equal(state.CurrentRevisionId, Value(run.Workflow.Finish(run.RunId)).SelectedRevisionId);
    }

    [Fact]
    public void Validate_RemovalSatisfiesTwoRestrictions_CountedOnce()
    {
        using var run = new Fixture(Deck(101, Card(First), Card(Third)), thirdIllegal: true,
            constraints: new AgentConstraints { GameChangerCap = 1 });
        var preview = run.Preview(removes: [Card(Third)]);
        AssertFeasibility(preview, blocked: false, mandatory: 1, excess: 0);
        Assert.Equal(AgentGameChangerCapStatus.Fail, Assert.IsType<AgentGameChangerCapResult>(preview.Baseline.Validation.GameChangerCap).Status);
        Assert.Empty(preview.Candidate.Validation.Failures);

        run.SeedChild(Deck(100, Card(First), Card(Third)));
        var tighter = run.Preview(removes: [Card(Third)]);
        var feasibility = AssertFeasibility(tighter, blocked: true, mandatory: 1, excess: 0);
        var conflict = Assert.Single(feasibility.Conflicts);
        Assert.Equal(AgentDeckValidationReason.CardCount, conflict.Reason);
        Assert.Contains(nameof(AgentDeckValidationReason.BannedCard), conflict.Detail);
        Assert.Contains("minimum removal count is 1", conflict.Detail);

        var finish = run.Workflow.Finish(run.RunId);
        Assert.Equal(AgentErrorCode.BlockedInfeasible, finish.Error);
        Assert.Contains(nameof(AgentDeckValidationReason.CardCount), finish.Diagnostic!);
    }

    private static AgentRevisionFeasibility AssertFeasibility(
        AgentRevisionPreview preview, bool blocked, long mandatory, long excess)
    {
        var feasibility = Assert.IsType<AgentRevisionFeasibility>(preview.Baseline.Validation.Feasibility);
        Assert.Equal(mandatory, feasibility.MandatoryRemovals);
        Assert.Equal(excess, feasibility.RemainingGameChangerExcess);
        Assert.Equal(mandatory + excess, feasibility.MinimumRequiredRemovals);
        if (blocked)
        {
            Assert.NotEmpty(feasibility.Conflicts);
            Assert.Equal(AgentEvaluationStoppingReason.BlockedInfeasible, preview.Evaluation.StoppingReason);
            var gate = Assert.Single(preview.Evaluation.Gates, gate => gate.ErrorCode == AgentErrorCode.BlockedInfeasible);
            foreach (var conflict in feasibility.Conflicts)
            {
                Assert.Contains(conflict.Reason.ToString(), gate.Reason);
            }
        }
        else
        {
            Assert.Empty(feasibility.Conflicts);
            Assert.DoesNotContain(preview.Evaluation.Gates, gate => gate.ErrorCode == AgentErrorCode.BlockedInfeasible);
        }

        return feasibility;
    }

    [Fact]
    public void Compare_ConformPhasePreviews_ComparableWhenOffendersInherited()
    {
        using var run = new Fixture(Deck(103, Card(First), Card(Second)),
            constraints: new AgentConstraints
            {
                ProhibitedCards = [First, Second]
            },
            goals: [Castability()]);
        var reference = run.Evaluate(run.Preview(removes: [Card(First)]), 40, 60);
        var candidate = run.Evaluate(run.Preview(removes: [Card(Second)]), 40, 70);

        foreach (var preview in new[] { reference, candidate })
        {
            Assert.Equal(AgentEvaluationDecision.Accepted, preview.Evaluation.Decision);
            Assert.Contains(preview.Evaluation.Gates, gate => gate.Status == AgentEvaluationGateStatus.Diagnostic
                && gate.ValidationReason == AgentDeckValidationReason.ProhibitedCard);
        }

        var ranked = Value(run.Workflow.Compare(run.RunId, reference.Id, candidate.Id));
        Assert.Equal(AgentEvaluationDecision.Accepted, ranked.Decision);
        var improvement = Assert.Single(ranked.Goals);
        Assert.Equal(AgentGoalEvaluationStatus.Improved, improvement.Status);
        Assert.Equal(60m, improvement.Measurement!.Before);
        Assert.Equal(70m, improvement.Measurement!.After);
        Assert.Contains(ranked.Gates, gate => gate.Status == AgentEvaluationGateStatus.Diagnostic
            && gate.ValidationReason == AgentDeckValidationReason.ProhibitedCard);

        var failed = run.Evaluate(run.Preview(removes: [Card(Land)]), 40, 80);
        Assert.Equal(AgentEvaluationDecision.Rejected, failed.Evaluation.Decision);
        Assert.Contains(failed.Evaluation.Gates, gate => gate.Status == AgentEvaluationGateStatus.Failed
            && gate.ValidationReason == AgentDeckValidationReason.Conform);

        var failedCandidate = run.Workflow.Compare(run.RunId, reference.Id, failed.Id);
        var failedReference = run.Workflow.Compare(run.RunId, failed.Id, candidate.Id);
        foreach (var comparison in new[] { failedCandidate, failedReference })
        {
            Assert.Null(comparison.Value);
            Assert.Equal(AgentErrorCode.RevisionNotComparable, comparison.Error);
            Assert.Contains("fails a shared comparison gate", comparison.Diagnostic!);
        }
    }

    [Fact]
    public void Rollback_AuthorizationForOtherTarget_Rejects()
    {
        using var run = new Fixture(Deck(103, Card(First), Card(Second)));
        var authorizedAncestor = run.Apply(run.Preview(removes: [Card(First)]));
        var before = run.Apply(run.Preview(removes: [Card(Second)]));
        var authorization = run.Authorize(authorizedAncestor.CurrentRevisionId);

        var rollback = run.Workflow.Rollback(run.RunId, before.CurrentRevisionId, run.Initial.RevisionId, authorization);

        Assert.Null(rollback.Value);
        Assert.Equal(AgentErrorCode.UserAuthorizationRequired, rollback.Error);
        Assert.Contains("exact target revision", rollback.Diagnostic!);
        var after = run.State;
        Assert.Equal(before.CurrentRevisionId, after.CurrentRevisionId);
        Assert.Equal(before.GetChargedCost(), after.GetChargedCost());
        Assert.Equal(before.Reservations.Count, after.Reservations.Count);
        Assert.Equal(before.Decisions.Count, after.Decisions.Count);
    }

    [Fact]
    public void Rollback_UserAuthorizedStaleCurrent_Rejects()
    {
        using var run = new Fixture(Deck(103, Card(First), Card(Second)));
        var expected = run.Apply(run.Preview(removes: [Card(First)]));
        var authorization = run.Authorize(run.Initial.RevisionId);
        var before = run.Apply(run.Preview(removes: [Card(Second)]));

        var rollback = run.Workflow.Rollback(run.RunId, expected.CurrentRevisionId, run.Initial.RevisionId, authorization);

        Assert.Null(rollback.Value);
        Assert.Equal(AgentErrorCode.StaleRevision, rollback.Error);
        var after = run.State;
        Assert.Equal(before.CurrentRevisionId, after.CurrentRevisionId);
        Assert.Equal(before.GetChargedCost(), after.GetChargedCost());
        Assert.Equal(before.Reservations.Count, after.Reservations.Count);
        Assert.Equal(before.Decisions.Count, after.Decisions.Count);
    }

    [Fact]
    public void Compare_UnknownGateOnEitherPreview_NotComparableBothOrders()
    {
        using var run = new Fixture(Deck(103, Card(First), Card(Second)),
            constraints: new AgentConstraints
            {
                GameChangerCap = 2
            });
        var first = run.Preview(removes: [Card(First)]);
        var second = run.Preview(removes: [Card(Second)]);
        run.CatalogAvailable = false;
        var unknown = run.Preview(removes: [Card(Land)]);
        Assert.Contains(unknown.Evaluation.Gates, gate => gate.Status == AgentEvaluationGateStatus.Unknown
            && gate.ValidationReason == AgentDeckValidationReason.GameChangerCapUnknown);
        Assert.DoesNotContain(unknown.Evaluation.Gates, gate => gate.Status == AgentEvaluationGateStatus.Failed);

        var unknownFirst = run.Workflow.Compare(run.RunId, unknown.Id, first.Id);
        var unknownSecond = run.Workflow.Compare(run.RunId, first.Id, unknown.Id);
        foreach (var comparison in new[] { unknownFirst, unknownSecond })
        {
            Assert.Null(comparison.Value);
            Assert.Equal(AgentErrorCode.RevisionNotComparable, comparison.Error);
            Assert.Equal("At least one preview lacks compatible evidence or fails a shared comparison gate.",
                comparison.Diagnostic);
        }

        Value(run.Workflow.Compare(run.RunId, first.Id, second.Id));
        Value(run.Workflow.Compare(run.RunId, second.Id, first.Id));
    }

    [Fact]
    public void Compare_ArgumentOrder_SameComparability()
    {
        using var run = new Fixture(Deck(103, Card(First), Card(Second)),
            goals: [Castability() with
            {
                IsHard = true
            }]);
        var preview = run.Preview(removes: [Card(First)]);
        var missingBaselineEvidence = Value(run.Workflow.Evaluate(run.RunId, preview.Id, null,
            Evidence(preview.Candidate.Revision, 60, "snapshot")));
        var fullEvidence = run.Evaluate(run.Preview(removes: [Card(Second)]), 40, 70);
        Assert.Contains(missingBaselineEvidence.Evaluation.Gates,
            gate => gate.Status == AgentEvaluationGateStatus.Unknown);

        var missingFirst = run.Workflow.Compare(run.RunId, missingBaselineEvidence.Id, fullEvidence.Id);
        var missingSecond = run.Workflow.Compare(run.RunId, fullEvidence.Id, missingBaselineEvidence.Id);

        Assert.Equal(AgentErrorCode.RevisionNotComparable, missingFirst.Error);
        Assert.Equal(missingFirst.Error, missingSecond.Error);
    }
}
