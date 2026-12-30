using DeckFlow.Core.Agent;
using DeckFlow.Core.Tests.Agent.Fixtures;
using Xunit;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentAnalyzeWorkflowFixture;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentAnalyzeGoalEvidenceTests
{
    /// <summary>CLI import charges one observation for an atomic pair without adding a measurement proposal.</summary>
    [Fact]
    public async Task Analyze_Import_MeasuresPair()
    {
        var producer = new AgentGoalEvidenceProducerFixture();
        using var run = new AgentAnalyzeCommandFixture(goal: RoleGoal(), goalEvidenceProducer: producer);
        var imported = await run.ImportFullVersionAsync();
        var state = run.State;

        Assert.Equal(1, producer.Calls);
        Assert.Equal(1, state.GetChargedCost().Observations);
        Assert.Equal(1, state.GetChargedCost().Proposals);
        Assert.Equal(2, state.GoalMeasurements.Count);
        Assert.Equal(1m, state.GoalMeasurements[run.Initial.RevisionId][0].Evidence!.Result!.Value);
        Assert.Equal(2m, state.GoalMeasurements[imported][0].Evidence!.Result!.Value);
    }

    /// <summary>Exhausted observations leave imported versions available with unknown measured goals.</summary>
    [Fact]
    public async Task Analyze_Import_BudgetExhausted_SucceedsGoalsUnknown()
    {
        var producer = new AgentGoalEvidenceProducerFixture();
        using var run = new AgentAnalyzeCommandFixture(goal: RoleGoal(), goalEvidenceProducer: producer);
        run.ExhaustObservationBudget();
        var before = run.State.GetChargedCost();
        var imported = await run.ImportFullVersionAsync();

        Assert.Equal(0, producer.Calls);
        Assert.Equal(before.Observations, run.State.GetChargedCost().Observations);
        Assert.Empty(run.State.GoalMeasurements);
        var report = await run.CompareAsync();
        Assert.Equal(AgentAnalyzeRankingRelation.Incomparable, Assert.Single(report.Ranking).Relation);
        Assert.Contains(report.Unknowns, finding => finding.VersionId == imported
            && finding.Reason.Contains("ramp", StringComparison.Ordinal));
    }

    /// <summary>Import measurements alone can support version ordering.</summary>
    [Fact]
    public async Task Analyze_Compare_OrdersOnProducedEvidence()
    {
        using var run = new AgentAnalyzeCommandFixture(goal: RoleGoal(),
            goalEvidenceProducer: new AgentGoalEvidenceProducerFixture());
        var imported = await run.ImportFullVersionAsync();

        var report = await run.CompareAsync();

        Assert.Equal(2, report.Ranking.Count);
        Assert.Equal(AgentAnalyzeRankingRelation.Ordered, report.Ranking[0].Relation);
        Assert.Equal(imported, Assert.Single(report.Ranking[0].VersionIds));
        Assert.Equal(run.Initial.RevisionId, Assert.Single(report.Ranking[1].VersionIds));
        Assert.Empty(report.Unknowns);
        Assert.Empty(report.Notices);
    }

    [Fact]
    public async Task CompareAnalyzeVersions_ReusedImportMeasurement_ReportsNotice()
    {
        var producer = new AgentGoalEvidenceProducerFixture { OmitOnCalls = [2] };
        using var run = new AgentAnalyzeCommandFixture(goal: RoleGoal(), goalEvidenceProducer: producer);
        var imported = await run.ImportFullVersionAsync();
        var original = run.State.GoalMeasurements[imported][0].Evidence!;
        await AssertOkAsync(run.PreviewAsync(imported));

        var report = await run.CompareAsync();

        Assert.True(run.State.GoalMeasurements[imported][0].Reused);
        var notice = Assert.Single(report.Notices);
        Assert.Equal(imported, notice.VersionId);
        Assert.Equal(original.EvidenceId, Assert.Single(notice.EvidenceIds));
        Assert.Contains(original.EvidenceId, report.Ranking.SelectMany(group => group.EvidenceIds));
        Assert.Equal($"Goal 0 (ramp): Evaluated revision reused an earlier measurement from {original.ObservedAt:O} "
            + $"after a later omission with reason \"{AgentGoalEvidenceProducerFixture.Omission}\".", notice.Reason);
    }

    /// <summary>Preview judgments become strategic evidence for an imported base revision.</summary>
    [Fact]
    public async Task Analyze_ImportThenAssessedPreview_StrategicFromPreview()
    {
        using var run = NewRun(RoleGoal(), StrategyGoal());
        var producer = new AgentGoalEvidenceProducerFixture();
        var workflow = run.WorkflowWithGoalEvidence(producer);
        var imported = RegisterImport(run);
        Value(await workflow.MeasureImportAsync(run.RunId, imported.RevisionId));
        var preview = await PreviewFromImportAsync(run, workflow, imported, new AgentPreviewStrategicAssessment
        {
            GoalIndex = 1,
            Baseline = new AgentStrategicJudgment { Assessment = AgentQualitativeAssessment.Neutral, Reason = "Imported plan." },
            Candidate = new AgentStrategicJudgment { Assessment = AgentQualitativeAssessment.Favorable, Reason = "Refined plan." }
        });

        var report = Value(workflow.CompareAnalyzeVersions(run.RunId));
        var state = run.State;
        Assert.Equal(2, state.GetChargedCost().Observations);
        Assert.Equal(2, producer.Calls);
        foreach (var version in new[] { imported.RevisionId, preview.Candidate.Revision.RevisionId })
        {
            var judgment = state.GoalJudgments[version][1];
            Assert.Contains(report.Ranking.SelectMany(group => group.EvidenceIds), id => id == judgment.EvidenceId);
            Assert.DoesNotContain(report.Unknowns, finding => finding.VersionId == version && finding.ComparedToVersionId is null);
        }
    }

    /// <summary>An unassessed strategic goal prevents ordering a measured import.</summary>
    [Fact]
    public async Task Analyze_MixedGoals_UnassessedImport_Unordered()
    {
        using var run = NewRun(RoleGoal(), StrategyGoal());
        var workflow = run.WorkflowWithGoalEvidence(new AgentGoalEvidenceProducerFixture());
        var imported = RegisterImport(run);
        Value(await workflow.MeasureImportAsync(run.RunId, imported.RevisionId));

        var report = Value(workflow.CompareAnalyzeVersions(run.RunId));

        Assert.Equal(AgentAnalyzeRankingRelation.Incomparable, Assert.Single(report.Ranking).Relation);
        Assert.Contains(report.Unknowns, finding => finding.VersionId == imported.RevisionId
            && finding.Reason.Contains("StrategicAssessment", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Analyze_UnknownRequiredPackage_ReportsReasonAndBlocksOrdering()
    {
        const string subject = "undefined-package";
        // Why: A soft undefined package reaches pairwise ranking as Unknown without excluding either version.
        var packageGoal = new AgentGoal
        {
            Kind = AgentGoalKind.RequiredPackage,
            Subject = subject,
            Unit = AgentGoalUnit.None,
            Direction = AgentGoalDirection.Maintain,
            Priority = 2,
        };
        using var run = NewRun(RoleGoal(), packageGoal);
        var workflow = run.WorkflowWithGoalEvidence(new AgentGoalEvidenceProducerFixture());
        var imported = RegisterImport(run);
        Value(await workflow.MeasureImportAsync(run.RunId, imported.RevisionId));

        var report = Value(workflow.CompareAnalyzeVersions(run.RunId));

        var ranking = Assert.Single(report.Ranking);
        Assert.Equal(AgentAnalyzeRankingRelation.Incomparable, ranking.Relation);
        Assert.Contains(run.Initial.RevisionId, ranking.VersionIds);
        Assert.Contains(imported.RevisionId, ranking.VersionIds);
        Assert.NotEmpty(ranking.EvidenceIds);
        var unknown = Assert.Single(report.Unknowns, finding => finding.VersionId == imported.RevisionId
            && finding.ComparedToVersionId == run.Initial.RevisionId);
        Assert.Contains(subject, unknown.Reason, StringComparison.Ordinal);
        Assert.Contains("The required package could not be verified on the evaluated revision.", unknown.Reason, StringComparison.Ordinal);
    }

    /// <summary>A later preview measurement replaces the stored import measurement for comparison.</summary>
    [Fact]
    public async Task Analyze_LatestMeasurementWins()
    {
        using var run = NewRun(RoleGoal());
        var workflow = run.WorkflowWithGoalEvidence(new AgentGoalEvidenceProducerFixture());
        var imported = RegisterImport(run);
        Value(await workflow.MeasureImportAsync(run.RunId, imported.RevisionId));
        var before = run.State.GoalMeasurements[imported.RevisionId][0].Evidence!;
        Assert.Equal(2m, before.Result!.Value);

        // Why: Both previews use the run timestamp so stored write order decides which measurement wins.
        var earlierWorkflow = run.WorkflowWithGoalEvidence(new AgentGoalEvidenceProducerFixture
        {
            Clock = new FixedClock(Now)
        });
        var earlier = await PreviewFromImportAsync(run, earlierWorkflow, imported, addition: Id(3));
        var earlierEvidence = earlier.Baseline.GoalEvidence[0];
        var preview = await PreviewFromImportAsync(run, workflow, imported);
        var after = run.State.GoalMeasurements[imported.RevisionId][0].Evidence!;
        var report = Value(workflow.CompareAnalyzeVersions(run.RunId));

        Assert.Equal(1m, after.Result!.Value);
        Assert.Contains(preview.Candidate.Revision.RevisionId, report.Ranking[0].VersionIds);
        Assert.Contains(earlier.Candidate.Revision.RevisionId, report.Ranking[0].VersionIds);
        Assert.Equal(AgentAnalyzeRankingRelation.Tied, report.Ranking[1].Relation);
        Assert.Contains(imported.RevisionId, report.Ranking[1].VersionIds);
        Assert.Contains(after.EvidenceId, report.Ranking[1].EvidenceIds);
        var evidenceIds = report.Ranking.SelectMany(group => group.EvidenceIds);
        Assert.DoesNotContain(before.EvidenceId, evidenceIds);
        Assert.DoesNotContain(earlierEvidence.EvidenceId, evidenceIds);
    }

    /// <summary>Explicit goal-index observations still win over produced measurements.</summary>
    [Fact]
    public async Task Analyze_FixtureGoalIndexEvidence_StillRead()
    {
        using var run = new AgentAnalyzeCommandFixture(goal: RoleGoal(),
            goalEvidenceProducer: new AgentGoalEvidenceProducerFixture());
        var imported = await run.ImportFullVersionAsync();
        var baselineEvidence = run.RecordGoal(run.Initial.RevisionId, 4);
        var importedEvidence = run.RecordGoal(imported, 1);

        var report = await run.CompareAsync();

        Assert.Equal(run.Initial.RevisionId, Assert.Single(report.Ranking[0].VersionIds));
        Assert.Equal(imported, Assert.Single(report.Ranking[1].VersionIds));
        var evidenceIds = report.Ranking.SelectMany(group => group.EvidenceIds);
        Assert.Contains(baselineEvidence, evidenceIds);
        Assert.Contains(importedEvidence, evidenceIds);
    }

    private static AgentWorkflowFixture NewRun(params AgentGoal[] goals) =>
        new(Request(AgentMode.Analyze, Deck(100)) with { Goals = goals });

    private static AgentGoal StrategyGoal() => new() { Kind = AgentGoalKind.StrategicAssessment, Priority = 2 };

    private static AgentDeckRevision RegisterImport(AgentWorkflowFixture run) =>
        Value(run.Store.ImportAnalyzeVersion(run.RunId, Deck(100, Card(Id(1))), run.Catalog.Names));

    private static async Task<AgentRevisionPreview> PreviewFromImportAsync(
        AgentWorkflowFixture run, AgentRevisionWorkflow workflow, AgentDeckRevision imported,
        AgentPreviewStrategicAssessment? assessment = null, Guid? addition = null) =>
        Value(await workflow.PreviewAsync(run.RunId, new AgentRevisionChangeSet
        {
            BaseRevisionId = imported.RevisionId,
            Adds = [Card(addition ?? Id(2))],
            Removes = [Card(Island)]
        }, baselineEvidence: null, rationale: null, resolveCards: null,
            strategicAssessments: assessment is null ? null : [assessment]));

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => now;
    }
}
