using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Tests.Agent.Fixtures;
using Xunit;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Exercises the stored revision workflow with scripted proposals and fixed synthetic observations.</summary>
public sealed class AgentWorkflowTests
{
    /// <summary>Checks that finish identifies which applied revisions contributed to the selected deck.</summary>
    [Fact]
    public void Finish_AfterRollback_MarksOnlySelectedLineage()
    {
        var restored = Card(Id(1));
        var removedByAncestor = Card(Id(2));
        var removedBySecondAncestor = Card(Id(3));
        var removedBySelected = Card(Id(4));
        var deck = Deck(103, restored, removedByAncestor, removedBySecondAncestor, removedBySelected);
        using var run = new AgentWorkflowFixture(Request(AgentMode.Trim, deck));

        var discarded = run.Apply(run.Preview([], [restored])).CurrentRevisionId;
        Value(run.Workflow.Rollback(run.RunId, discarded, run.Initial.RevisionId, new AgentRollbackAuthorization
        {
            AuthorizedBy = AgentAuthority.User,
            RunId = Guid.Parse(run.RunId),
            TargetRevisionId = run.Initial.RevisionId
        }));
        var ancestor = run.Apply(run.Preview([], [removedByAncestor])).CurrentRevisionId;
        var secondAncestor = run.Apply(run.Preview([], [removedBySecondAncestor])).CurrentRevisionId;
        var selected = run.Apply(run.Preview([], [removedBySelected])).CurrentRevisionId;

        Assert.Equal(selected, run.Finish().SelectedRevisionId);
        var outcome = run.Outcome();
        Assert.Equal(selected, outcome.SelectedRevisionId);
        Assert.Collection(outcome.AppliedRevisions,
            revision =>
            {
                Assert.Equal(discarded, revision.RevisionId);
                Assert.False(revision.IsInSelectedLineage);
                Assert.Equal(restored, Assert.Single(revision.Removes).Card);
            },
            revision =>
            {
                Assert.Equal(ancestor, revision.RevisionId);
                Assert.True(revision.IsInSelectedLineage);
                Assert.Equal(removedByAncestor, Assert.Single(revision.Removes).Card);
            },
            revision =>
            {
                Assert.Equal(secondAncestor, revision.RevisionId);
                Assert.True(revision.IsInSelectedLineage);
                Assert.Equal(removedBySecondAncestor, Assert.Single(revision.Removes).Card);
            },
            revision =>
            {
                Assert.Equal(selected, revision.RevisionId);
                Assert.True(revision.IsInSelectedLineage);
                Assert.Equal(removedBySelected, Assert.Single(revision.Removes).Card);
            });
        var removed = new[] { removedByAncestor, removedBySecondAncestor, removedBySelected };
        Assert.Equal(deck.Except(removed).OrderBy(card => card.Zone).ThenBy(card => card.CardId),
            outcome.Decklist);
        Assert.Equal(100, outcome.Decklist.Sum(card => card.Quantity));
    }

    /// <summary>Trims an oversized sealed pool while preserving required paths, locks and cast intent.</summary>
    [Fact]
    public async Task Trim_150CardComboPool_Exactly100PreservesRequiredPaths()
    {
        const string packageId = "required-combo";
        var commander = Card(AgentWorkflowFixture.Commander, zone: AgentZone.CommandZone);
        var pool = new[] { commander }.Concat(Enumerable.Range(1, 149).Select(i => Card(Id(i)))).ToArray();
        var packageCards = new[] { Card(Id(1)), Card(Id(2)) };
        var titan = Card(Id(99));
        using var run = new AgentWorkflowFixture(Request(AgentMode.Trim, pool) with
        {
            Constraints = new AgentConstraints
            {
                LockedCards = [Card(Id(3))],
                RequiredPackages = [new AgentRequiredPackage { Id = packageId, Cards = packageCards, RequiresSpellbookEvidence = true }]
            },
            CardIntents =
            [
                new AgentCardIntent
                {
                    CardId = titan.CardId,
                    CastIntent = AgentCastIntent.Never,
                    Authority = AgentAuthority.User,
                    Required = true,
                    IntendedUse = "Shuffle the graveyard into the library."
                }
            ],
            Goals = [new AgentGoal { Kind = AgentGoalKind.RequiredPackage, IsHard = true, Subject = packageId }]
        });
        Assert.Equal(150, pool.Length);
        Assert.Equal(AgentPoolMode.OriginalOnly, run.Spec.Pool.Mode);
        Assert.True(run.Spec.Pool.RemovalsOnly);

        var factoryCalls = 0;
        var providerCalls = 0;
        var discovery = await run.AttemptDiscoveryAsync(() => factoryCalls++, () => providerCalls++);
        Assert.Equal(AgentErrorCode.UnsupportedPool, discovery.Code);
        Assert.Equal(0, factoryCalls);
        Assert.Equal(0, providerCalls);
        Assert.DoesNotContain(run.State.Reservations, reservation => reservation.Operation == AgentOperation.Observe);

        var outside = Card(Id(150));
        var invalid = run.Preview([outside], [Card(Id(149))]);
        Assert.Contains(invalid.Evaluation.Gates, gate =>
            gate.Status == AgentEvaluationGateStatus.Failed && gate.ValidationReason == AgentDeckValidationReason.Pool);
        Assert.Equal(AgentErrorCode.RevisionRejected, run.Workflow.Apply(run.RunId, invalid.Id).Error);
        Assert.Equal(run.Initial.RevisionId, run.State.CurrentRevisionId);

        var required = Path(packageId, "required", "Win the game", packageCards);
        var standalone = Card(Id(100));
        var optional = Path("standalone-engine", "converter", "Infinite mana", standalone, Card(Id(4)));
        var alternate = Path("in-deck-engine", "converter", "Infinite mana", Card(Id(5)), Card(Id(4)));
        var shared = Path("second-dependent-path", "draw", "Infinite card draw", standalone, Card(Id(6)));
        AgentComboPath[] paths = [required, optional, alternate, shared];
        var originalInventory = run.Inventory(run.Initial, paths);
        var protectedRemovals = new[]
        {
            (Card: packageCards[0], Reason: AgentDeckValidationReason.RequiredPackage),
            (Card: Card(Id(3)), Reason: AgentDeckValidationReason.LockedQuantity)
        };
        foreach (var (card, reason) in protectedRemovals)
        {
            var preview = run.Preview([], [card]);
            var candidate = preview.Candidate.Revision;
            preview = run.Evaluate(preview, run.WithInventory(run.Initial, originalInventory),
                run.WithInventory(candidate, run.Inventory(candidate, paths)));
            Assert.Equal(AgentEvaluationDecision.Rejected, preview.Evaluation.Decision);
            Assert.Contains(preview.Evaluation.Gates, gate =>
                gate.Status == AgentEvaluationGateStatus.Failed && gate.ValidationReason == reason);
            Assert.Equal(AgentErrorCode.RevisionRejected, run.Workflow.Apply(run.RunId, preview.Id).Error);
            Assert.Equal(run.Initial.RevisionId, run.State.CurrentRevisionId);
        }

        var removed = pool.Skip(100).ToArray();
        string[] rationales =
        [
            "Cut independently strong cards with poor synergy, including the replaceable standalone engine.",
            "Cut remaining filler while retaining the required package and shuffle-only titan."
        ];
        var expectedCount = 150;
        foreach (var (batch, rationale) in removed.Chunk(25).Zip(rationales))
        {
            var preview = run.Preview([], batch, rationale);
            var duplicate = run.Preview([], batch, "Different rationale for the same edits.");
            Assert.Equal(preview.Id, duplicate.Id);
            Assert.Equal(rationale, duplicate.Rationale?.Text);
            var before = preview.Baseline.Revision;
            var after = preview.Candidate.Revision;
            preview = run.Evaluate(preview, run.WithInventory(before, run.Inventory(before, paths)),
                run.WithInventory(after, run.Inventory(after, paths)));
            Assert.Equal(AgentEvaluationDecision.Accepted, preview.Evaluation.Decision);
            Assert.True(preview.Evaluation.TrimCountProgress);
            Assert.Equal(expectedCount -= batch.Length, after.Entries.Sum(card => card.Quantity));
            Assert.All(after.Entries, card => Assert.Contains(card, pool));
            Assert.All(packageCards, card => Assert.Contains(card, after.Entries));
            Assert.Contains(Card(Id(3)), after.Entries);
            Assert.Contains(titan, after.Entries);
            Assert.Equal(after.RevisionId, run.Apply(preview).CurrentRevisionId);
        }

        var finished = run.Finish();
        var outcome = run.Outcome();
        Assert.Equal(finished.SelectedRevisionId, outcome.SelectedRevisionId);
        Assert.True(outcome.IsFinalized);
        // Why: Finish keeps the accepted trim's comparison; AlreadySatisfied is only for an unedited baseline.
        Assert.Equal(AgentEvaluationStoppingReason.Satisfied, outcome.StoppingReason);
        Assert.Equal(100, outcome.Decklist.Sum(card => card.Quantity));
        Assert.Equal(commander, Assert.Single(outcome.Decklist, card => card.Zone == AgentZone.CommandZone));
        Assert.All(outcome.Decklist, card => Assert.Contains(card, pool.Take(100)));
        Assert.Equal(packageId, Assert.Single(outcome.PreservedRequiredPackageIds));
        Assert.Empty(outcome.LostRequiredPackageIds);
        Assert.Empty(outcome.UnverifiedRequiredPackageIds);
        Assert.Equal(rationales, outcome.AppliedRevisions.Select(revision => revision.Rationale?.Text));
        Assert.All(outcome.AppliedRevisions, revision => Assert.Empty(revision.Adds));
        var recordedRemovals = outcome.AppliedRevisions.SelectMany(revision => revision.Removes).ToArray();
        Assert.Equal(removed, recordedRemovals.Select(removal => removal.Card));
        Assert.All(recordedRemovals, removal =>
        {
            Assert.True(removal.ComboImpact.AbsenceKnown);
            Assert.DoesNotContain(removal.ComboImpact.AffectedPaths, path => path.Id == packageId);
        });

        var impact = originalInventory.AssessRemoval(standalone.CardId, outcome.Decklist);
        var reported = Assert.Single(recordedRemovals, removal => removal.Card == standalone).ComboImpact;
        Assert.True(impact.SharedBottleneck);
        Assert.True(reported.SharedBottleneck);
        Assert.Equal(new[] { optional.Id, shared.Id }, impact.AffectedPaths.Select(path => path.Id));
        Assert.Equal(impact.AffectedPaths.Select(path => path.Id), reported.AffectedPaths.Select(path => path.Id));
        Assert.Equal(alternate.Id, Assert.Single(impact.VerifiedAlternatives).Id);
        Assert.Equal(alternate.Id, Assert.Single(reported.VerifiedAlternatives).Id);
        var partialOutcome = run.Outcome(originalInventory with { AbsenceKnown = false });
        var partialImpact = partialOutcome.AppliedRevisions.SelectMany(revision => revision.Removes)
            .Single(removal => removal.Card == standalone).ComboImpact;
        Assert.False(partialImpact.AbsenceKnown);
        Assert.Equal(alternate.Id, Assert.Single(partialImpact.VerifiedAlternatives).Id);
        Assert.Contains(partialOutcome.Uncertainties, reason => reason.Contains(standalone.CardId.ToString("D"), StringComparison.Ordinal));

        var castability = run.State.GetIntentModel().AssessCastability(finished.SelectedRevisionId, [titan.CardId],
            _ => throw new InvalidOperationException("The shuffle-only titan should have no castability assessment."));
        Assert.Equal(titan.CardId, Assert.Single(castability.ExcludedNeverCastCardIds));
        Assert.Empty(castability.Targets);

        var report = run.FinishReport(finished);
        Assert.Equal(50, report.GetProperty("removes").GetArrayLength());
        var reportedOutcome = report.GetProperty("outcome");
        Assert.Equal(100, reportedOutcome.GetProperty("decklist").GetArrayLength());
        var reportedFirstBatch = reportedOutcome.GetProperty("appliedRevisions")[0];
        Assert.Equal(rationales[0], reportedFirstBatch.GetProperty("rationale").GetProperty("text").GetString());
        Assert.Equal(25, reportedFirstBatch.GetProperty("removes").GetArrayLength());
    }

    /// <summary>Accepts the same swap only when the sealed measurements show improved resource conversion.</summary>
    [Fact]
    public void Tune_ResourceConversionBottleneck_EvidenceResponsive()
    {
        var converter = Card(Id(1));
        var standaloneDraw = Card(Id(2));
        var replacement = Card(Id(3));
        var request = Request(AgentMode.Tune, Deck(100, converter, standaloneDraw, Card(Id(4)), Card(Id(5)))) with
        {
            Goals = [ConversionGoal() with { MinimumImprovement = 1 }]
        };
        using var run = new AgentWorkflowFixture(request);
        var rationale = "The deck already draws heavily. Replace a strong standalone draw spell with a resource converter. "
            + new string('x', AgentUntrustedText.MaxLength);
        var preview = run.Preview([replacement], [standaloneDraw], rationale);
        var before = preview.Baseline.Revision;
        var after = preview.Candidate.Revision;
        var unchanged = run.Evaluate(preview, run.Measure(before, 1), run.Measure(after, 1));
        Assert.Equal(AgentGoalEvaluationStatus.Neutral, Assert.Single(unchanged.Evaluation.Goals).Status);
        Assert.Equal(AgentEvaluationDecision.ExplorationOnly, unchanged.Evaluation.Decision);
        Assert.Equal(AgentErrorCode.RevisionExplorationOnly, run.Workflow.Apply(run.RunId, preview.Id).Error);
        Assert.Equal(run.Initial.RevisionId, run.State.CurrentRevisionId);
        Assert.Equal(AgentErrorCode.NoEligibleRevision, run.Workflow.Finish(run.RunId).Error);

        using var rejectedRun = new AgentWorkflowFixture(request);
        var rejectedPreview = rejectedRun.Preview([replacement], [standaloneDraw], rationale);
        var improved = rejectedRun.Evaluate(rejectedPreview,
            rejectedRun.Measure(rejectedPreview.Baseline.Revision, 1), rejectedRun.Measure(rejectedPreview.Candidate.Revision, 2));
        Assert.Equal(unchanged.Id, improved.Id);
        Assert.Equal(unchanged.Changes, improved.Changes);
        Assert.Equal(AgentEvaluationDecision.Accepted, improved.Evaluation.Decision);
        var goal = Assert.Single(improved.Evaluation.Goals);
        Assert.Equal(AgentGoalEvaluationStatus.Improved, goal.Status);
        Assert.Equal(1m, goal.Measurement!.Before);
        Assert.Equal(2m, goal.Measurement.After);
        Value(rejectedRun.Workflow.Reject(rejectedRun.RunId, improved.Id, "Hold for a second review."));
        var pendingOutcome = rejectedRun.Outcome();
        Assert.False(pendingOutcome.IsFinalized);
        Assert.Null(pendingOutcome.StoppingReason);
        Assert.Empty(pendingOutcome.AppliedRevisions);
        using var acceptedRun = new AgentWorkflowFixture(request);
        var acceptedPreview = acceptedRun.Preview([replacement], [standaloneDraw], rationale);
        var accepted = acceptedRun.Evaluate(acceptedPreview,
            acceptedRun.Measure(acceptedPreview.Baseline.Revision, 1), acceptedRun.Measure(acceptedPreview.Candidate.Revision, 2));
        acceptedRun.Apply(accepted);

        Assert.Equal(accepted.Candidate.Revision.RevisionId, acceptedRun.Finish().SelectedRevisionId);
        var outcome = acceptedRun.Outcome();
        var applied = Assert.Single(outcome.AppliedRevisions);
        Assert.Equal(replacement, Assert.Single(applied.Adds));
        var removal = Assert.Single(applied.Removes);
        Assert.Equal(standaloneDraw, removal.Card);
        Assert.False(removal.ComboImpact.AbsenceKnown);
        Assert.Contains(outcome.Uncertainties, reason => reason.Contains(standaloneDraw.CardId.ToString("D"), StringComparison.Ordinal));
        var stored = Assert.IsType<AgentUntrustedText>(applied.Rationale);
        Assert.Equal(rationale[..AgentUntrustedText.MaxLength], stored.Text);
        Assert.Equal(rationale.Length, stored.OriginalLength);
        Assert.True(stored.Truncated);
        Assert.Equal("untrusted", stored.Label);
    }

    /// <summary>Keeps a resource-only loop distinct from a verified win and refuses to finish on missing goal evidence.</summary>
    [Fact]
    public void Tune_MissingOutletUnknown_NoInventedWin()
    {
        var engine = Card(Id(1));
        var untapper = Card(Id(2));
        using var run = new AgentWorkflowFixture(Request(AgentMode.Tune, Deck(100, engine, untapper)) with
        {
            Goals = [new AgentGoal { Kind = AgentGoalKind.StrategicAssessment, Subject = "Verified win outlet" }]
        });
        var preview = run.Preview([Card(Id(4))], [Card(Island)]);
        var resourcePath = Path("resource-loop", "resource", "Infinite colored mana", engine, untapper);
        var before = preview.Baseline.Revision;
        var after = preview.Candidate.Revision;
        var inventory = run.Inventory(after, resourcePath);
        var path = Assert.Single(inventory.Included);
        Assert.True(path.IsVerified);
        Assert.Equal(AgentComboOutcome.ResourceOnly, path.Outcome);
        Assert.Empty(path.WinOutlets);
        Assert.DoesNotContain(inventory.Included, route => route.Outcome == AgentComboOutcome.WinOutcome);
        Assert.Empty(inventory.AssessRemoval(Island, after.Entries).AffectedPaths);

        var assessed = run.Evaluate(preview, run.WithInventory(before, run.Inventory(before, resourcePath)),
            run.WithInventory(after, inventory));
        Assert.Equal(AgentGoalEvaluationStatus.Unknown, Assert.Single(assessed.Evaluation.Goals).Status);
        Assert.Equal(AgentEvaluationDecision.ExplorationOnly, assessed.Evaluation.Decision);
        Assert.Equal(AgentErrorCode.RevisionEvidenceMissing, run.Workflow.Apply(run.RunId, assessed.Id).Error);
        var finish = run.Workflow.Finish(run.RunId);
        Assert.Equal(AgentErrorCode.NoEligibleRevision, finish.Error);
        Assert.Null(finish.Value);
        Assert.False(run.Outcome().IsFinalized);
    }

    /// <summary>Rejects contradictory bounds at init and refuses to select a revision below a sealed hard floor.</summary>
    [Fact]
    public void Tune_ConflictingFloors_Blocked()
    {
        var request = Request(AgentMode.Tune, Deck(100, Card(Id(1))));
        var floor = ConversionGoal() with { IsHard = true, Floor = 3 };
        var contradictory = Initialize(request with { Goals = [floor, floor with { Floor = null, Ceiling = 2 }] });
        Assert.Equal(AgentErrorCode.ContradictoryConstraints, contradictory.Error);
        Assert.Null(contradictory.Spec);

        // The approved pool has only two converters. Even adding the second one cannot reach the floor.
        var replacement = Card(Id(3));
        using var run = new AgentWorkflowFixture(request with
        {
            PoolMode = AgentPoolMode.ApprovedList,
            ApproveAllLegal = false,
            ApprovedPool = [.. request.InitialDeck, replacement],
            Goals = [floor]
        });
        var preview = run.Preview([replacement], [Card(Island)]);
        var evaluated = run.Evaluate(preview, run.Measure(preview.Baseline.Revision, 1), run.Measure(preview.Candidate.Revision, 2));
        Assert.Equal(AgentEvaluationDecision.Rejected, evaluated.Evaluation.Decision);
        Assert.Equal(AgentEvaluationStoppingReason.Blocked, evaluated.Evaluation.StoppingReason);
        Assert.False(Assert.Single(evaluated.Evaluation.Goals).MeetsBounds);
        Assert.Contains(evaluated.Evaluation.Gates, gate => gate.Status == AgentEvaluationGateStatus.Failed && gate.GoalIndex == 0);
        Assert.Equal(AgentErrorCode.RevisionRejected, run.Workflow.Apply(run.RunId, evaluated.Id).Error);
        Assert.Equal(run.Initial.RevisionId, run.State.CurrentRevisionId);
        var finish = run.Workflow.Finish(run.RunId);
        Assert.Equal(AgentErrorCode.NoEligibleRevision, finish.Error);
        Assert.Null(finish.Value);
        Assert.Null(run.State.Finalization);
    }

    /// <summary>Finishes an already satisfied deck on its initial revision with zero applied changes.</summary>
    [Fact]
    public void Tune_AlreadySatisfied_NoEdits()
    {
        using var run = new AgentWorkflowFixture(Request(AgentMode.Tune, Deck(100, Card(Id(1)))) with
        {
            Goals = [new AgentGoal { Kind = AgentGoalKind.DeckCount, Unit = AgentGoalUnit.Count, Direction = AgentGoalDirection.Maintain }]
        });

        var final = run.Finish();
        Assert.Equal(run.Initial.RevisionId, final.SelectedRevisionId);
        var decision = Assert.Single(run.State.Decisions);
        Assert.Equal(AgentOperation.Finish, decision.Operation);
        var evaluation = Value(run.Store.ReadBlob(run.RunId, Assert.Single(decision.EvidenceHashes)))
            .Deserialize<AgentEvaluationResult>(AgentCommandJson.Stored);
        Assert.Equal(AgentEvaluationDecision.NoEdit, Assert.IsType<AgentEvaluationResult>(evaluation).Decision);
        var outcome = run.Outcome();
        Assert.Equal(AgentEvaluationStoppingReason.AlreadySatisfied, outcome.StoppingReason);
        Assert.True(outcome.IsFinalized);
        Assert.Empty(outcome.AppliedRevisions);
        Assert.Equal(run.Initial.Entries.OrderBy(card => card.Zone).ThenBy(card => card.CardId), outcome.Decklist);
        var report = run.FinishReport(final);
        Assert.Empty(report.GetProperty("adds").EnumerateArray());
        Assert.Empty(report.GetProperty("removes").EnumerateArray());
    }

    /// <summary>Recovers a durable reservation, rejects degraded goal evidence and records proposal exhaustion.</summary>
    [Fact]
    public void Workflow_DegradedKnowledgeAndBudget_NoFalseSuccess()
    {
        using var run = new AgentWorkflowFixture(Request(AgentMode.Tune, Deck(100, Card(Id(1)))) with
        {
            Goals = [ConversionGoal() with { IsHard = true, Floor = 2 }]
        }, proposals: 1);
        var changes = new AgentRevisionChangeSet
        {
            BaseRevisionId = run.Initial.RevisionId,
            Adds = [Card(Id(3))],
            Removes = [Card(Island)]
        };
        var key = AgentRunStore.RevisionContentHash(changes);
        var pending = Value(run.Store.ReserveRevisionProposal(run.RunId, changes.BaseRevisionId, key));
        Assert.Equal(AgentReservationStatus.Pending, pending.Status);
        run.Reopen();
        Assert.Equal(pending, Assert.Single(run.State.Reservations));
        Assert.Equal(1, run.State.GetChargedCost().Proposals);

        var preview = run.Preview(changes.Adds, changes.Removes);
        Assert.Equal(key, preview.Id);
        Assert.Equal(pending.ReservationId, preview.Candidate.Revision.RevisionId);
        Assert.Equal(AgentReservationStatus.Succeeded, Assert.Single(run.State.Reservations).Status);
        Assert.Equal(1, run.State.GetChargedCost().Proposals);
        var evaluated = run.Evaluate(preview,
            run.Measure(preview.Baseline.Revision, 1, AgentEvidenceStatus.Unavailable, AgentEvidenceCompleteness.Partial),
            run.Measure(preview.Candidate.Revision, 2, AgentEvidenceStatus.Partial, AgentEvidenceCompleteness.Partial));
        Assert.Equal(AgentGoalEvaluationStatus.Unknown, Assert.Single(evaluated.Evaluation.Goals).Status);
        Assert.Equal(AgentErrorCode.RevisionEvidenceMissing, run.Workflow.Apply(run.RunId, evaluated.Id).Error);
        Assert.Equal(AgentErrorCode.BudgetExhausted, run.Propose([Card(Id(4))], [Card(Island)]).Error);
        const string healthReason = "Provider returned a private diagnostic.";
        var observation = Value(run.Store.Reserve(run.RunId, AgentOperation.Observe));
        Value(run.Store.Complete(run.RunId, observation.ReservationId, AgentReservationStatus.Failed,
            new AgentEvidence<string>
            {
                Tool = "combos",
                Provider = AgentProvider.Spellbook,
                DeckRevisionId = run.Initial.RevisionId,
                ObservedAt = Now,
                Status = AgentEvidenceStatus.Unavailable
            }, new AgentObservationHealth
            {
                Tool = "combos",
                Source = AgentProvider.Spellbook,
                ParameterHash = key,
                ObservedAt = Now,
                Status = AgentEvidenceStatus.Unavailable,
                Reason = healthReason
            }, cacheKey: null));
        Assert.Equal(healthReason, Assert.Single(run.State.ObservationHealth).Reason);

        var finish = run.Workflow.Finish(run.RunId);
        Assert.Equal(AgentErrorCode.NoEligibleRevision, finish.Error);
        Assert.Null(finish.Value);

        var outcome = run.Outcome();
        Assert.False(outcome.IsFinalized);
        Assert.Equal(run.Initial.RevisionId, outcome.SelectedRevisionId);
        Assert.Equal(AgentEvaluationStoppingReason.Exhausted, outcome.StoppingReason);
        Assert.Empty(outcome.AppliedRevisions);
        Assert.Contains("Observation 'combos' from Spellbook reported Unavailable.", outcome.Uncertainties);
        Assert.DoesNotContain(healthReason, JsonSerializer.Serialize(outcome));
        Assert.Contains(outcome.Uncertainties, reason => reason.Contains("Unavailable", StringComparison.Ordinal));
        Assert.Contains(outcome.Uncertainties, reason => reason.Contains("Partial", StringComparison.Ordinal));
        Assert.Contains(outcome.Uncertainties, reason => reason.Contains("Required goal evidence is unknown", StringComparison.Ordinal));
    }

    /// <summary>Repairs a zero-cap violation through strictly decreasing offender quantities at exactly 100 cards.</summary>
    [Fact]
    public void Conform_ZeroGameChangerFromViolatingDeck_Exactly100()
    {
        var first = Card(Id(1));
        var second = Card(Id(2));
        using var run = new AgentWorkflowFixture(Request(AgentMode.Tune, Deck(100, first, second)) with
        {
            Constraints = new AgentConstraints { GameChangerCap = 0 }
        });
        Assert.Equal(AgentErrorCode.NoEligibleRevision, run.Workflow.Finish(run.RunId).Error);
        var unchanged = run.Preview([Card(Id(4))], [Card(Island)]);
        Assert.Equal(2L, unchanged.Baseline.Validation.GameChangerCap!.GameChangerQuantity);
        Assert.Equal(2L, unchanged.Candidate.Validation.GameChangerCap!.GameChangerQuantity);
        Assert.Contains(unchanged.Evaluation.Gates, gate =>
            gate.Status == AgentEvaluationGateStatus.Failed && gate.ValidationReason == AgentDeckValidationReason.Conform);
        Assert.Equal(AgentErrorCode.RevisionRejected, run.Workflow.Apply(run.RunId, unchanged.Id).Error);

        var firstRepair = run.Evaluate(run.Preview([Card(Island)], [first]), null, null);
        Assert.Equal(AgentEvaluationDecision.Accepted, firstRepair.Evaluation.Decision);
        Assert.Equal(1L, firstRepair.Candidate.Validation.GameChangerCap!.GameChangerQuantity);
        Assert.Equal(AgentGameChangerCapStatus.Fail, firstRepair.Candidate.Validation.GameChangerCap.Status);
        Assert.Equal(100, firstRepair.Candidate.Validation.TotalCardCount);
        Assert.Contains(firstRepair.Evaluation.Gates, gate =>
            gate.Status == AgentEvaluationGateStatus.Diagnostic && gate.ValidationReason == AgentDeckValidationReason.GameChangerCap);
        run.Apply(firstRepair);
        Assert.Equal(AgentErrorCode.NoEligibleRevision, run.Workflow.Finish(run.RunId).Error);
        Assert.Null(run.State.Finalization);

        var lastRepair = run.Evaluate(run.Preview([Card(Island)], [second]), null, null);
        Assert.Equal(AgentEvaluationDecision.Accepted, lastRepair.Evaluation.Decision);
        Assert.Equal(0L, lastRepair.Candidate.Validation.GameChangerCap!.GameChangerQuantity);
        Assert.Equal(AgentGameChangerCapStatus.Pass, lastRepair.Candidate.Validation.GameChangerCap.Status);
        Assert.Empty(lastRepair.Candidate.InheritedViolations);
        run.Apply(lastRepair);
        Assert.Equal(lastRepair.Candidate.Revision.RevisionId, run.Finish().SelectedRevisionId);
        var outcome = run.Outcome();
        Assert.True(outcome.IsFinalized);
        Assert.Equal(100, outcome.Decklist.Sum(card => card.Quantity));
        Assert.Equal(new[] { first, second }, outcome.AppliedRevisions.Select(revision => Assert.Single(revision.Removes).Card));
        Assert.DoesNotContain(outcome.Decklist, card => card.CardId == first.CardId || card.CardId == second.CardId);
    }

    /// <summary>Resolves an approved addition and uses the persisted name in subsequent commands.</summary>
    [Fact]
    public async Task TunePreview_AddOutsideCatalog_ResolvesAndPersists()
    {
        using var run = new AgentPreviewResolutionFixture();
        await run.InitAsync();

        var card = AgentPreviewResolutionFixture.AddedCard;
        Assert.DoesNotContain(card, run.CatalogNames.Keys);
        Assert.Equal(0, run.State.GetChargedCost().Proposals);
        var (previewId, preview) = await run.PreviewAsync(card);
        Assert.Equal("Accepted", preview.GetProperty("evaluation").GetProperty("decision").GetString());
        Assert.Equal(1, run.Requests);
        Assert.Equal<int?>(1, run.ProposalsAtFirstRequest);
        Assert.Equal(1, run.State.GetChargedCost().Proposals);
        Assert.Single(run.State.CatalogExtensionHashes);
        var names = run.CatalogNames;
        Assert.Equal(AgentPreviewResolutionFixture.ResolvedName, names[card]);
        Assert.DoesNotContain(names.Values, name =>
            name.Contains(AgentPreviewResolutionFixture.ProposalRationale, StringComparison.Ordinal));

        var requests = run.Requests;
        var (secondId, _) = await run.PreviewAsync(card, removeLand: true);
        Assert.NotEqual(previewId, secondId);
        Assert.Equal(requests, run.Requests);
        Assert.Single(run.State.CatalogExtensionHashes);

        run.Apply(previewId);
        var finish = run.Finish();
        var decklist = Assert.IsType<string>(finish.GetProperty("untrusted").GetProperty("decklist").GetString());
        Assert.Contains("1 " + AgentPreviewResolutionFixture.ResolvedName, decklist.Split('\n').Select(line => line.TrimEnd('\r')));
        Assert.DoesNotContain(AgentPreviewResolutionFixture.ProposalRationale, decklist);
        Assert.Equal(requests, run.Requests);
    }

    /// <summary>Rejects unlisted additions before any Scryfall request when required permissions are missing.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(AgentProviderData.CardId)]
    [InlineData(AgentProviderData.CardName)]
    public async Task TunePreview_ScryfallNotAuthorized_NoResolutionCalls(AgentProviderData? allowedData)
    {
        using var run = new AgentPreviewResolutionFixture
        {
            ScryfallAllowedData = allowedData is { } data ? [data] : []
        };
        await run.InitAsync();
        var before = run.State;

        var error = await Assert.ThrowsAsync<AgentCommandException>(
            () => run.PreviewAsync(AgentPreviewResolutionFixture.AddedCard));

        Assert.Equal(AgentErrorCode.UnsupportedProvider, error.Code);
        Assert.Equal(0, run.Requests);
        AssertChargedWithoutCatalogExtension(before, run.State);
    }

    /// <summary>Charges resolution attempts that return no card or a different Scryfall ID.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TunePreview_ResolutionFailsOrMismatched_RevisionEvidenceMissingCharged(bool mismatchedId)
    {
        using var run = new AgentPreviewResolutionFixture
        {
            ReturnMissingCard = !mismatchedId,
            ReturnMismatchedId = mismatchedId
        };
        await run.InitAsync();
        var before = run.State;

        var error = await Assert.ThrowsAsync<AgentCommandException>(
            () => run.PreviewAsync(AgentPreviewResolutionFixture.AddedCard));

        Assert.Equal(AgentErrorCode.RevisionEvidenceMissing, error.Code);
        Assert.Equal(1, run.Requests);
        AssertChargedWithoutCatalogExtension(before, run.State);
    }

    /// <summary>Blocks the fifth nested request and retains its proposal charge.</summary>
    [Fact]
    public async Task TunePreview_NestedRequestCapExceeded_FailsCharged()
    {
        using var run = new AgentPreviewResolutionFixture { IdentityAttempts = AgentCostTable.MaxNestedRequests + 1 };
        await run.InitAsync();
        var before = run.State;

        var error = await Assert.ThrowsAsync<AgentCommandException>(
            () => run.PreviewAsync(AgentPreviewResolutionFixture.AddedCard));

        Assert.Equal(AgentErrorCode.RevisionEvidenceMissing, error.Code);
        Assert.Equal(AgentCostTable.MaxNestedRequests, run.Requests);
        AssertChargedWithoutCatalogExtension(before, run.State);
    }

    /// <summary>Rejects a Trim addition through the sealed pool without calling Scryfall.</summary>
    [Fact]
    public async Task TrimPreview_OutsideCard_NoResolutionCalls()
    {
        using var run = new AgentPreviewResolutionFixture(AgentMode.Trim);
        await run.InitAsync();

        var (_, preview) = await run.PreviewAsync(AgentPreviewResolutionFixture.AddedCard);

        var evaluation = preview.GetProperty("evaluation");
        Assert.Equal("Rejected", evaluation.GetProperty("decision").GetString());
        Assert.Contains(evaluation.GetProperty("gates").EnumerateArray(), gate =>
            gate.TryGetProperty("validationReason", out var reason) && reason.GetString() == "Pool");
        Assert.Equal(0, run.Requests);
        Assert.Empty(run.State.CatalogExtensionHashes);
    }

    /// <summary>Rejects an addition outside the ApprovedList pool without calling Scryfall.</summary>
    [Fact]
    public async Task TunePreview_OutsideApprovedPool_NoResolutionCalls()
    {
        using var run = new AgentPreviewResolutionFixture();
        await run.InitAsync();

        var (_, preview) = await run.PreviewAsync(AgentPreviewResolutionFixture.OutsideCard);

        var evaluation = preview.GetProperty("evaluation");
        Assert.Equal("Rejected", evaluation.GetProperty("decision").GetString());
        Assert.Contains(evaluation.GetProperty("gates").EnumerateArray(), gate =>
            gate.TryGetProperty("validationReason", out var reason) && reason.GetString() == "Pool");
        Assert.Equal(0, run.Requests);
        Assert.Empty(run.State.CatalogExtensionHashes);
    }

    private static void AssertChargedWithoutCatalogExtension(AgentRunState before, AgentRunState after)
    {
        Assert.Equal(before.GetChargedCost().Proposals + 1, after.GetChargedCost().Proposals);
        var reservation = Assert.Single(after.Reservations);
        Assert.Equal(AgentReservationStatus.Failed, reservation.Status);
        Assert.Equal(before.BlobHashes.ToArray(), after.BlobHashes.ToArray());
        Assert.Empty(after.CatalogExtensionHashes);
        Assert.Empty(after.RevisionPreviews);
    }

    private static AgentGoal ConversionGoal() => new()
    {
        Kind = AgentGoalKind.RoleCount,
        Subject = "Draw-to-resource conversion",
        Unit = AgentGoalUnit.Count,
        Direction = AgentGoalDirection.Increase
    };
}
