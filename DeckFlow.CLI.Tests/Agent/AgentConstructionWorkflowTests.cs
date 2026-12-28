using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Tests.Agent.Fixtures;
using Xunit;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Exercises commander deck construction through the stored revision workflow.</summary>
public sealed class AgentConstructionWorkflowTests
{
    /// <summary>Builds and finishes a legal deck from a commander and a sealed pool.</summary>
    [Fact]
    public void Build_ApprovedPoolAndCommander_Legal100()
    {
        using var run = new AgentWorkflowFixture(BuildRequest());
        foreach (var quantity in new[] { 25, 25, 25, 24 })
        {
            var preview = run.Preview([Card(Island, quantity)], []);
            Assert.Equal(AgentEvaluationDecision.Accepted, preview.Evaluation.Decision);
            run.Apply(preview);
        }

        Assert.Equal(run.State.CurrentRevisionId, run.Finish().SelectedRevisionId);
        var outcome = run.Outcome();
        Assert.True(outcome.IsFinalized);
        Assert.Equal(AgentEvaluationStoppingReason.Satisfied, outcome.StoppingReason);
        Assert.Equal(new[] { CommanderCard(), Card(Island, 99) }.OrderBy(card => card.Zone), outcome.Decklist);
    }

    [Fact]
    public async Task Preview_BuildFinalCandidateWithUnfavorableStrategy_CannotApply()
    {
        using var run = new AgentWorkflowFixture(BuildRequest(Deck(76)) with
        {
            Goals = [new AgentGoal { Kind = AgentGoalKind.StrategicAssessment }]
        });
        var original = run.State.CurrentRevisionId;
        var preview = await PreviewWithStrategy(run, [Card(Island, 24)], [],
            AgentQualitativeAssessment.Neutral, AgentQualitativeAssessment.Unfavorable);

        Assert.Equal(AgentEvaluationDecision.Rejected, preview.Evaluation.Decision);
        Assert.Equal(AgentEvaluationStoppingReason.Blocked, preview.Evaluation.StoppingReason);
        Assert.Contains("Strategic goal 0 requires a Favorable assessment.", preview.Evaluation.Reason);
        Assert.Equal(AgentErrorCode.RevisionRejected, run.Workflow.Apply(run.RunId, preview.Id).Error);
        Assert.Equal(original, run.State.CurrentRevisionId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AgentQualitativeAssessment.Unfavorable)]
    public async Task Finish_BuildWithAppliedStrategicJudgment_RequiresFavorable(
        AgentQualitativeAssessment? revisedAssessment)
    {
        var replacement = Card(Id(1));
        using var run = new AgentWorkflowFixture(BuildRequest(Deck(76)) with
        {
            ApprovedPool = [Card(Island, 99), replacement],
            BatchLimits = new AgentBatchLimits { Adds = 25, Removes = 1 },
            Goals = [new AgentGoal { Kind = AgentGoalKind.StrategicAssessment }]
        });
        var preview = await PreviewWithStrategy(run, [Card(Island, 24)], [],
            AgentQualitativeAssessment.Neutral, AgentQualitativeAssessment.Favorable);
        Assert.Equal(AgentEvaluationDecision.Accepted, preview.Evaluation.Decision);
        Assert.Equal(AgentEvaluationStoppingReason.Satisfied, preview.Evaluation.StoppingReason);
        run.Apply(preview);

        var appliedId = preview.Candidate.Revision.RevisionId;
        if (revisedAssessment is { } assessment)
        {
            var later = await PreviewWithStrategy(run, [replacement], [Card(Island)],
                assessment, AgentQualitativeAssessment.Favorable);
            Assert.Equal(appliedId, later.Baseline.Revision.RevisionId);
            Assert.Equal(AgentEvaluationDecision.Accepted, later.Evaluation.Decision);
            Assert.Equal(assessment, run.State.GoalJudgments[appliedId][0].Judgment.Assessment);
        }

        var finish = run.Workflow.Finish(run.RunId);

        if (revisedAssessment.HasValue)
        {
            Assert.Equal(AgentErrorCode.NoEligibleRevision, finish.Error);
            Assert.Null(finish.Value);
            Assert.Contains("Strategic goal 0 requires a Favorable assessment.", finish.Diagnostic);
            Assert.Contains("Unfavorable", finish.Diagnostic);
            Assert.Null(run.State.Finalization);
            Assert.Equal(appliedId, run.State.CurrentRevisionId);
        }
        else
        {
            var finalized = Value(finish);
            Assert.Equal(appliedId, finalized.SelectedRevisionId);
            Assert.Equal(AgentEvaluationStoppingReason.Satisfied, run.Outcome().StoppingReason);
        }
    }

    [Theory]
    [InlineData(AgentQualitativeAssessment.Neutral)]
    [InlineData(AgentQualitativeAssessment.Unfavorable)]
    public async Task BuildOutcome_CompleteBuildWithDowngradedStrategicJudgment_ReportsCurrentEvaluation(
        AgentQualitativeAssessment assessment)
    {
        var replacement = Card(Id(1));
        using var run = new AgentWorkflowFixture(BuildRequest(Deck(76)) with
        {
            ApprovedPool = [Card(Island, 99), replacement],
            BatchLimits = new AgentBatchLimits { Adds = 25, Removes = 1 },
            Goals = [new AgentGoal { Kind = AgentGoalKind.StrategicAssessment }]
        });
        var preview = await PreviewWithStrategy(run, [Card(Island, 24)], [],
            AgentQualitativeAssessment.Neutral, AgentQualitativeAssessment.Favorable);
        Assert.Equal(AgentEvaluationDecision.Accepted, preview.Evaluation.Decision);
        Assert.Equal(AgentEvaluationStoppingReason.Satisfied, preview.Evaluation.StoppingReason);
        run.Apply(preview);

        var appliedId = preview.Candidate.Revision.RevisionId;
        var later = await PreviewWithStrategy(run, [replacement], [Card(Island)],
            assessment, AgentQualitativeAssessment.Favorable);
        Assert.Equal(appliedId, later.Baseline.Revision.RevisionId);
        Assert.Equal(AgentEvaluationDecision.Accepted, later.Evaluation.Decision);
        Assert.Equal(assessment, run.State.GoalJudgments[appliedId][0].Judgment.Assessment);

        var outcome = Value(run.Workflow.BuildOutcome(run.RunId));

        Assert.Equal(appliedId, outcome.SelectedRevisionId);
        Assert.False(outcome.IsFinalized);
        Assert.Equal(AgentEvaluationStoppingReason.NoImprovementAmongEvaluated, outcome.StoppingReason);
        Assert.Null(run.State.Finalization);
        Assert.Equal(AgentEvaluationStoppingReason.Satisfied, run.Outcome().StoppingReason);
    }

    [Fact]
    public async Task BuildOutcome_CompleteFavorableUnfinishedBuild_KeepsStoredEvaluation()
    {
        using var run = new AgentWorkflowFixture(BuildRequest(Deck(76)) with
        {
            ApprovedPool = [Card(Island, 99)],
            BatchLimits = new AgentBatchLimits { Adds = 24 },
            Goals = [new AgentGoal { Kind = AgentGoalKind.StrategicAssessment }]
        });
        var preview = await PreviewWithStrategy(run, [Card(Island, 24)], [],
            AgentQualitativeAssessment.Neutral, AgentQualitativeAssessment.Favorable);
        run.Apply(preview);

        var outcome = Value(run.Workflow.BuildOutcome(run.RunId));

        Assert.False(outcome.IsFinalized);
        Assert.Equal(AgentEvaluationStoppingReason.Satisfied, outcome.StoppingReason);
        Assert.Equal(run.Outcome().StoppingReason, outcome.StoppingReason);
    }

    [Fact]
    public async Task Finish_BuildCallerFavorableThenJudgmentDowngraded_NoEligibleRevision()
    {
        var replacement = Card(Id(1));
        using var run = new AgentWorkflowFixture(BuildRequest(Deck(76)) with
        {
            ApprovedPool = [Card(Island, 99), replacement],
            BatchLimits = new AgentBatchLimits { Adds = 25, Removes = 1 },
            Goals = [new AgentGoal { Kind = AgentGoalKind.StrategicAssessment }]
        });
        var preview = run.Preview([Card(Island, 24)], []);
        var baselineEvidence = CallerEvidence(AgentGoalEvidenceEnvelope.Create(run.Spec, preview.Baseline.Revision,
            AgentGoalKind.StrategicAssessment,
            new AgentGoalObservation { Assessment = AgentQualitativeAssessment.Neutral, Reason = "r" }, "1", Now));
        var candidateEvidence = CallerEvidence(AgentGoalEvidenceEnvelope.Create(run.Spec, preview.Candidate.Revision,
            AgentGoalKind.StrategicAssessment,
            new AgentGoalObservation { Assessment = AgentQualitativeAssessment.Favorable, Reason = "r" }, "1", Now));

        preview = run.Evaluate(preview, baselineEvidence, candidateEvidence);
        Assert.Equal(AgentEvaluationDecision.Accepted, preview.Evaluation.Decision);
        run.Apply(preview);
        var appliedId = preview.Candidate.Revision.RevisionId;

        await PreviewWithStrategy(run, [replacement], [Card(Island)],
            AgentQualitativeAssessment.Unfavorable, AgentQualitativeAssessment.Favorable);
        Assert.Equal(AgentQualitativeAssessment.Unfavorable, run.State.GoalJudgments[appliedId][0].Judgment.Assessment);

        var finish = run.Workflow.Finish(run.RunId);

        Assert.Equal(AgentErrorCode.NoEligibleRevision, finish.Error);
        Assert.Null(finish.Value);
        Assert.Contains("Strategic goal 0 requires a Favorable assessment.", finish.Diagnostic);
        Assert.Null(run.State.Finalization);
    }

    /// <summary>Defers final packages and absolute goal targets until the deck is complete.</summary>
    [Fact]
    public async Task Apply_BuildCallerFavorableOverUnfavorableJudgment_Rejected()
    {
        var replacement = Card(Id(1));
        using var run = new AgentWorkflowFixture(BuildRequest(Deck(76)) with
        {
            ApprovedPool = [Card(Island, 99), replacement],
            BatchLimits = new AgentBatchLimits { Adds = 25, Removes = 1 },
            Goals = [new AgentGoal { Kind = AgentGoalKind.StrategicAssessment }]
        });
        var startingRevisionId = run.State.CurrentRevisionId;
        var preview = await PreviewWithStrategy(run, [Card(Island, 24)], [],
            AgentQualitativeAssessment.Neutral, AgentQualitativeAssessment.Unfavorable);
        Assert.Equal(AgentQualitativeAssessment.Unfavorable,
            run.State.GoalJudgments[preview.Candidate.Revision.RevisionId][0].Judgment.Assessment);
        var baselineEvidence = CallerEvidence(AgentGoalEvidenceEnvelope.Create(run.Spec, preview.Baseline.Revision,
            AgentGoalKind.StrategicAssessment,
            new AgentGoalObservation { Assessment = AgentQualitativeAssessment.Neutral, Reason = "r" }, "1", Now));
        var candidateEvidence = CallerEvidence(AgentGoalEvidenceEnvelope.Create(run.Spec, preview.Candidate.Revision,
            AgentGoalKind.StrategicAssessment,
            new AgentGoalObservation { Assessment = AgentQualitativeAssessment.Favorable, Reason = "r" }, "1", Now));

        preview = run.Evaluate(preview, baselineEvidence, candidateEvidence);
        Assert.Equal(AgentEvaluationDecision.Accepted, preview.Evaluation.Decision);

        var applied = run.Workflow.Apply(run.RunId, preview.Id);

        Assert.Equal(AgentErrorCode.RevisionRejected, applied.Error);
        Assert.Null(applied.Value);
        Assert.Equal(startingRevisionId, run.State.CurrentRevisionId);
    }

    [Fact]
    public void Apply_BuildCallerEvidenceWithoutStoredJudgment_StillApplies()
    {
        var replacement = Card(Id(1));
        using var run = new AgentWorkflowFixture(BuildRequest(Deck(76)) with
        {
            ApprovedPool = [Card(Island, 99), replacement],
            BatchLimits = new AgentBatchLimits { Adds = 25, Removes = 1 },
            Goals = [new AgentGoal { Kind = AgentGoalKind.StrategicAssessment }]
        });
        var preview = run.Preview([Card(Island, 24)], []);
        var baselineEvidence = CallerEvidence(AgentGoalEvidenceEnvelope.Create(run.Spec, preview.Baseline.Revision,
            AgentGoalKind.StrategicAssessment,
            new AgentGoalObservation { Assessment = AgentQualitativeAssessment.Neutral, Reason = "r" }, "1", Now));
        var candidateEvidence = CallerEvidence(AgentGoalEvidenceEnvelope.Create(run.Spec, preview.Candidate.Revision,
            AgentGoalKind.StrategicAssessment,
            new AgentGoalObservation { Assessment = AgentQualitativeAssessment.Favorable, Reason = "r" }, "1", Now));

        preview = run.Evaluate(preview, baselineEvidence, candidateEvidence);
        var candidateId = preview.Candidate.Revision.RevisionId;
        Assert.False(run.State.GoalJudgments.ContainsKey(candidateId));

        var applied = run.Apply(preview);

        Assert.Equal(candidateId, applied.CurrentRevisionId);
    }

    [Fact]
    public void Build_FinalBatch_ValidatesFinalRequirements()
    {
        var packageCard = Card(Id(1));
        foreach (var supplyEvidence in new[] { false, true })
        {
            using var run = new AgentWorkflowFixture(BuildRequest() with
            {
                ApprovedPool = [Card(Island, 99), packageCard],
                Constraints = new AgentConstraints
                {
                    RequiredPackages = [new AgentRequiredPackage { Id = "required-card", Cards = [packageCard] }]
                },
                Goals = [RoleGoal()]
            });

            var first = run.Preview([Card(Island, 25)], []);
            first = run.Evaluate(first, run.Measure(first.Baseline.Revision, 4), run.Measure(first.Candidate.Revision, 3));
            run.Apply(first);
            var second = run.Preview([Card(Island, 25)], []);
            second = run.Evaluate(second, run.Measure(second.Baseline.Revision, 3), run.Measure(second.Candidate.Revision, 1));
            Assert.Equal(AgentEvaluationDecision.Accepted, second.Evaluation.Decision);
            Assert.Empty(second.Evaluation.Goals);
            run.Apply(second);
            run.Apply(run.Preview([Card(Island, 25)], []));

            var missingPackage = run.Preview([Card(Island, 24)], []);
            Assert.Equal(AgentEvaluationDecision.Rejected, missingPackage.Evaluation.Decision);
            Assert.Contains(missingPackage.Evaluation.Gates, gate =>
                gate.ValidationReason == AgentDeckValidationReason.RequiredPackage
                && gate.Status == AgentEvaluationGateStatus.Failed);
            Assert.NotNull(run.Workflow.Apply(run.RunId, missingPackage.Id).Error);

            var candidate = run.Preview([Card(Island, 23), packageCard], []);
            candidate = run.Evaluate(candidate, null, run.Measure(candidate.Candidate.Revision, 1));
            if (!supplyEvidence)
            {
                Assert.Equal(AgentErrorCode.RevisionRejected, run.Workflow.Apply(run.RunId, candidate.Id).Error);
                continue;
            }

            candidate = run.Evaluate(candidate, run.Measure(candidate.Baseline.Revision, 4), run.Measure(candidate.Candidate.Revision, 2));
            Assert.Equal(AgentEvaluationStoppingReason.Satisfied, candidate.Evaluation.StoppingReason);
            run.Apply(candidate);
            Assert.Equal(run.State.CurrentRevisionId, run.Finish().SelectedRevisionId);
        }
    }

    /// <summary>Reports unknown final goal evidence while retaining the applied draft.</summary>
    [Fact]
    public void Build_RequiredFactsUnknown_Incomplete()
    {
        using var run = new AgentWorkflowFixture(BuildRequest(Deck(76)) with { Goals = [RoleGoal()] });
        var final = run.Preview([Card(Island, 24)], []);
        Assert.Equal(AgentEvaluationStoppingReason.Blocked, final.Evaluation.StoppingReason);
        Assert.Equal(AgentErrorCode.RevisionEvidenceMissing, run.Workflow.Apply(run.RunId, final.Id).Error);
        Assert.NotNull(run.Workflow.Finish(run.RunId).Error);

        var outcome = run.Outcome();
        Assert.False(outcome.IsFinalized);
        Assert.Equal(AgentEvaluationStoppingReason.Blocked, outcome.StoppingReason);
        Assert.Contains(outcome.Uncertainties, reason => reason.StartsWith("Goal 0:", StringComparison.Ordinal));
        Assert.Equal(run.Initial.Entries.OrderBy(card => card.Zone), outcome.Decklist);
    }

    /// <summary>Returns the exact current draft when the proposal budget is spent.</summary>
    [Fact]
    public void Build_ExhaustedBudget_ReturnsHonestDraft()
    {
        using var run = new AgentWorkflowFixture(BuildRequest(), proposals: 1);
        var applied = run.Apply(run.Preview([Card(Island, 25)], []));

        Assert.Equal(AgentErrorCode.BudgetExhausted, run.Workflow.Finish(run.RunId).Error);
        var outcome = run.Outcome();
        Assert.False(outcome.IsFinalized);
        Assert.Equal(AgentEvaluationStoppingReason.Exhausted, outcome.StoppingReason);
        Assert.Equal(applied.CurrentRevisionId, outcome.SelectedRevisionId);
        Assert.Equal(26, outcome.Decklist.Sum(card => card.Quantity));
        Assert.Equal(new[] { CommanderCard(), Card(Island, 25) }.OrderBy(card => card.Zone), outcome.Decklist);
    }

    /// <summary>Restores an earlier valid draft during construction.</summary>
    [Fact]
    public void Build_Rollback_RestoresEarlierDraft()
    {
        using var run = new AgentWorkflowFixture(BuildRequest());
        var first = run.Apply(run.Preview([Card(Island, 25)], []));
        var second = run.Apply(run.Preview([Card(Island, 25)], []));

        var rollback = run.Workflow.Rollback(run.RunId, second.CurrentRevisionId, first.CurrentRevisionId);

        Assert.Null(rollback.Error);
        Assert.Equal(first.CurrentRevisionId, run.State.CurrentRevisionId);
        Assert.Equal(26, run.Outcome().Decklist.Sum(card => card.Quantity));
    }

    /// <summary>Uses preview save order even when proposals were reserved in the opposite order.</summary>
    [Fact]
    public void BuildOutcome_PreviewsSavedInReverseReservationOrder_UsesLastSavedAfterReload()
    {
        using var run = new AgentWorkflowFixture(BuildRequest(Deck(76)) with { Goals = [RoleGoal()] });
        var blockedChanges = new AgentRevisionChangeSet
        {
            BaseRevisionId = run.Initial.RevisionId,
            Adds = [Card(Island, 24)],
            Removes = []
        };
        var acceptedChanges = blockedChanges with { Adds = [Card(Island, 23)] };
        Assert.Null(run.Store.ReserveRevisionProposal(run.RunId, run.Initial.RevisionId,
            AgentRunStore.RevisionContentHash(blockedChanges)).Error);
        Assert.Null(run.Store.ReserveRevisionProposal(run.RunId, run.Initial.RevisionId,
            AgentRunStore.RevisionContentHash(acceptedChanges)).Error);

        var accepted = run.Preview(acceptedChanges.Adds, []);
        var blocked = run.Preview(blockedChanges.Adds, []);
        Assert.Equal(AgentEvaluationDecision.Accepted, accepted.Evaluation.Decision);
        Assert.Equal(AgentEvaluationStoppingReason.Blocked, blocked.Evaluation.StoppingReason);

        run.Reopen();
        Assert.Equal(new[] { blocked.Id, accepted.Id }, run.State.Reservations
            .Where(reservation => reservation.Status == AgentReservationStatus.Succeeded)
            .Select(reservation => reservation.PreviewKey));
        Assert.Contains(run.Outcome().Uncertainties,
            reason => reason.StartsWith("Goal 0:", StringComparison.Ordinal));
    }

    /// <summary>Reads the reserved preview from a run saved before preview order was recorded.</summary>
    [Fact]
    public void BuildOutcome_LegacyStateWithoutPreviewOrder_UsesSucceededReservationPreview()
    {
        using var run = new AgentWorkflowFixture(BuildRequest(Deck(76)) with { Goals = [RoleGoal()] });
        var preview = run.Preview([Card(Island, 24)], []);
        Assert.Equal(AgentEvaluationStoppingReason.Blocked, preview.Evaluation.StoppingReason);

        var envelope = JsonNode.Parse(File.ReadAllBytes(run.StatePath))!.AsObject();
        var payload = envelope["payload"]!.AsObject();
        Assert.True(payload.Remove("buildPreviewOrder"));
        envelope["sha256"] = AgentHash.Sha256(JsonSerializer.SerializeToUtf8Bytes(payload));
        File.WriteAllText(run.StatePath, envelope.ToJsonString());

        run.Reopen();
        var state = run.State;
        Assert.Null(state.BuildPreviewOrder);
        var reservation = Assert.Single(state.Reservations);
        Assert.Equal(AgentReservationStatus.Succeeded, reservation.Status);
        Assert.Equal(preview.Id, reservation.PreviewKey);
        Assert.Contains(run.Outcome().Uncertainties,
            reason => reason.StartsWith("Goal 0:", StringComparison.Ordinal));
    }

    /// <summary>Omits Build preview order when a different mode saves a reserved preview.</summary>
    [Theory]
    [InlineData(AgentMode.Tune)]
    [InlineData(AgentMode.Trim)]
    [InlineData(AgentMode.Analyze)]
    public void Preview_NonBuildReservation_OmitsBuildPreviewOrder(AgentMode mode)
    {
        using var run = new AgentWorkflowFixture(Request(mode, Deck(100)));
        var preview = run.Preview([], [Card(Island)]);

        using var document = JsonDocument.Parse(File.ReadAllBytes(run.StatePath));
        Assert.False(document.RootElement.GetProperty("payload").TryGetProperty("buildPreviewOrder", out _));

        run.Reopen();
        var state = run.State;
        var reservation = Assert.Single(state.Reservations);
        Assert.Equal(AgentReservationStatus.Succeeded, reservation.Status);
        Assert.Equal(preview.Id, reservation.PreviewKey);
        Assert.Null(state.BuildPreviewOrder);
    }

    /// <summary>Uses the newest preview even when it has the lower hash, in either evaluation order.</summary>
    [Theory]
    [InlineData(76, false)]
    [InlineData(77, true)]
    public void BuildOutcome_PreviewsStoredInDescendingHashOrder_UsesNewestAfterReload(int draftSize, bool blockedIsOlder)
    {
        // Why: These draft sizes give opposite hash orderings for the 99- and 100-card previews.
        using var run = new AgentWorkflowFixture(BuildRequest(Deck(draftSize)) with { Goals = [RoleGoal()] });
        var blocked = new AgentRevisionChangeSet
        {
            BaseRevisionId = run.Initial.RevisionId,
            Adds = [Card(Island, 100 - draftSize)],
            Removes = []
        };
        var accepted = blocked with { Adds = [Card(Island, 99 - draftSize)] };
        var older = blockedIsOlder ? blocked : accepted;
        var newer = blockedIsOlder ? accepted : blocked;

        var first = run.Preview(older.Adds, []);
        var last = run.Preview(newer.Adds, []);
        Assert.True(StringComparer.Ordinal.Compare(first.Id, last.Id) > 0);
        Assert.Equal(AgentEvaluationStoppingReason.Blocked, (blockedIsOlder ? first : last).Evaluation.StoppingReason);
        Assert.Equal(AgentEvaluationDecision.Accepted, (blockedIsOlder ? last : first).Evaluation.Decision);

        run.Reopen();
        var outcome = run.Outcome();
        Assert.Equal(!blockedIsOlder, outcome.Uncertainties.Any(
            reason => reason.StartsWith("Goal 0:", StringComparison.Ordinal)));
    }

    /// <summary>Rejects a legal card that was excluded from the Build pool.</summary>
    [Fact]
    public void Preview_BuildAddOutsideSealedPool_RejectsWithPoolFailure()
    {
        using var run = new AgentWorkflowFixture(BuildRequest());

        var preview = run.Preview([Card(Id(1))], []);

        Assert.Equal(AgentEvaluationDecision.Rejected, preview.Evaluation.Decision);
        Assert.Contains(preview.Candidate.Validation.Failures, issue => issue.Reason == AgentDeckValidationReason.Pool);
    }

    /// <summary>Rejects two approved adds when the sealed batch cap is one.</summary>
    [Fact]
    public void Preview_BuildAddsExceedSealedBatchCap_RejectsChangeSet()
    {
        var approved = Card(Id(1));
        using var run = new AgentWorkflowFixture(BuildRequest() with
        {
            ApprovedPool = [Card(Island, 99), approved],
            BatchLimits = new AgentBatchLimits { Adds = 1 }
        });

        var result = run.Propose([Card(Island), approved], []);

        Assert.Equal(AgentErrorCode.InvalidChangeSet, result.Error);
        Assert.Equal("Change set exceeds the sealed batch bounds.", result.Diagnostic);
    }

    private static AgentRevisionEvidence CallerEvidence(AgentEvidence<AgentGoalObservation> evidence) =>
        new() { Goals = new Dictionary<int, AgentEvidence<AgentGoalObservation>> { [0] = evidence } };

    private static async Task<AgentRevisionPreview> PreviewWithStrategy(
        AgentWorkflowFixture run, AgentCardQuantity[] adds, AgentCardQuantity[] removes,
        AgentQualitativeAssessment baseline, AgentQualitativeAssessment candidate) =>
        Value(await run.Workflow.PreviewAsync(run.RunId, new AgentRevisionChangeSet
        {
            BaseRevisionId = run.State.CurrentRevisionId,
            Adds = adds,
            Removes = removes
        }, baselineEvidence: null, rationale: null, resolveCards: null, strategicAssessments:
        [
            new AgentPreviewStrategicAssessment
            {
                GoalIndex = 0,
                Baseline = new AgentStrategicJudgment
                {
                    Assessment = baseline,
                    Reason = "Reviewed the strategy of the baseline deck."
                },
                Candidate = new AgentStrategicJudgment
                {
                    Assessment = candidate,
                    Reason = "Reviewed the strategy of the candidate deck."
                }
            }
        ]));

    private static AgentRunInitRequest BuildRequest(IReadOnlyList<AgentCardQuantity>? draft = null) =>
        Request(AgentMode.Build, draft ?? [CommanderCard()]) with
        {
            PoolMode = AgentPoolMode.ApprovedList,
            ApprovedPool = [Card(Island, 99)],
            ApproveAllLegal = false,
            BatchLimits = null
        };

    private static AgentCardQuantity CommanderCard() => Card(AgentWorkflowFixture.Commander, zone: AgentZone.CommandZone);

    private static AgentGoal RoleGoal() => new()
    {
        Kind = AgentGoalKind.RoleCount,
        Subject = "Draw-to-resource conversion",
        Unit = AgentGoalUnit.Count,
        Direction = AgentGoalDirection.Increase,
        Floor = 2
    };
}
