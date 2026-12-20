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

    /// <summary>Defers final packages and absolute goal targets until the deck is complete.</summary>
    [Fact]
    public void Build_FinalBatch_ValidatesFinalRequirements()
    {
        var packageCard = Card(Id(1));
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
        Assert.Equal(AgentErrorCode.RevisionRejected, run.Workflow.Apply(run.RunId, candidate.Id).Error);

        candidate = run.Evaluate(candidate, run.Measure(candidate.Baseline.Revision, 4), run.Measure(candidate.Candidate.Revision, 2));
        Assert.Equal(AgentEvaluationStoppingReason.Satisfied, candidate.Evaluation.StoppingReason);
        run.Apply(candidate);
        Assert.Equal(run.State.CurrentRevisionId, run.Finish().SelectedRevisionId);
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

    /// <summary>Uses the newest preview on the draft even when it has the lower hash.</summary>
    [Fact]
    public void BuildOutcome_PreviewsStoredInDescendingHashOrder_UsesNewestAfterReload()
    {
        using var run = new AgentWorkflowFixture(BuildRequest(Deck(76)) with { Goals = [RoleGoal()] });
        var blocked = new AgentRevisionChangeSet
        {
            BaseRevisionId = run.Initial.RevisionId,
            Adds = [Card(Island, 24)],
            Removes = []
        };
        var accepted = blocked with { Adds = [Card(Island, 23)] };
        var blockedIsOlder = StringComparer.Ordinal.Compare(
            AgentRunStore.RevisionContentHash(blocked), AgentRunStore.RevisionContentHash(accepted)) > 0;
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
