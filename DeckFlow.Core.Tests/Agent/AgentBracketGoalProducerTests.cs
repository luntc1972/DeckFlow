using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Tests.Agent.Fixtures;
using DeckFlow.Web.Services.Bracket;
using Microsoft.Extensions.DependencyInjection;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentBracketGoalProducerTests
{
    [Fact]
    public void Init_SoftBracketWithCountAndCeilingTwo_Accepts()
    {
        var result = Initialize(GoalRequest(BracketGoal()));
        Assert.Null(result.Error);
        Assert.Equal(BracketGoal(), Assert.Single(Assert.IsType<AgentRunSpec>(result.Spec).Goals));
    }

    [Theory]
    [InlineData(AgentGoalUnit.PercentagePoints, 2, null, null)]
    [InlineData(AgentGoalUnit.Count, 0, null, null)]
    [InlineData(AgentGoalUnit.Count, 6, null, null)]
    [InlineData(AgentGoalUnit.Count, 2, 1.5, null)]
    [InlineData(AgentGoalUnit.Count, 2, null, "floor")]
    public void Init_InvalidBracketShape_Rejects(AgentGoalUnit unit, int ceiling, double? floor, string? subject)
    {
        var goal = BracketGoal() with { Unit = unit, Ceiling = ceiling, Floor = (decimal?)floor, Subject = subject };
        Assert.Equal(AgentErrorCode.UnsupportedGoal, Initialize(GoalRequest(goal)).Error);
    }

    [Theory]
    [InlineData(2, AgentGoalEvaluationStatus.Improved, true)]
    [InlineData(4, AgentGoalEvaluationStatus.RegressionBeyondTolerance, false)]
    public async Task Preview_BracketFloorChanges_RecordsBothFloorsAndEvaluates(
        int candidateFloor, AgentGoalEvaluationStatus status, bool satisfied)
    {
        using var run = new AgentWorkflowFixture(GoalRequest(BracketGoal()));
        using var transport = new AgentRoleCountProducerFixture();
        var classifier = new BracketClassifier(run.Initial.RevisionId, candidateFloor);

        var preview = await PreviewAsync(run, transport, classifier);

        Assert.Equal(new[] { run.Initial.RevisionId, preview.Candidate.Revision.RevisionId }, classifier.Revisions);
        var baseline = Assert.IsType<AgentEvidence<AgentGoalObservation>>(
            run.State.GoalMeasurements[run.Initial.RevisionId][0].Evidence);
        var candidate = Assert.IsType<AgentEvidence<AgentGoalObservation>>(
            run.State.GoalMeasurements[preview.Candidate.Revision.RevisionId][0].Evidence);
        Assert.Equal(3m, baseline.Result!.Value);
        Assert.Equal((decimal)candidateFloor, candidate.Result!.Value);
        Assert.Equal("goal-bracket", candidate.Tool);
        Assert.Equal("1", candidate.Fingerprint.LocalVersion);
        var goal = Assert.Single(preview.Evaluation.Goals);
        Assert.Equal(status, goal.Status);
        Assert.Equal(satisfied, AgentEvaluationPolicy.IsSatisfied(goal, hasCandidate: true));
    }

    [Theory]
    [InlineData(true, true, "The Commander bracket floor is provisional.")]
    [InlineData(false, false, "Commander Spellbook combo data was unavailable.")]
    public async Task Preview_IncompleteBracketAssessment_ReportsUnknownWithReason(
        bool provisional, bool comboDataAvailable, string reason)
    {
        using var run = new AgentWorkflowFixture(GoalRequest(BracketGoal()));
        using var transport = new AgentRoleCountProducerFixture();
        var classifier = new BracketClassifier(run.Initial.RevisionId, 2, provisional, comboDataAvailable);

        var preview = await PreviewAsync(run, transport, classifier);

        var goal = Assert.Single(preview.Evaluation.Goals);
        Assert.Equal(AgentGoalEvaluationStatus.Unknown, goal.Status);
        Assert.Contains(reason, goal.Reason, StringComparison.Ordinal);
        Assert.Null(run.State.GoalMeasurements[preview.Candidate.Revision.RevisionId][0].Evidence);
    }

    [Theory]
    [InlineData("old-ruleset", "The sealed Commander ruleset differs from the current ruleset.")]
    [InlineData("", "The run has no sealed Commander ruleset.")]
    public async Task Preview_InvalidRulesetSeal_OmitsMeasurementAndReportsUnknown(string sealedId, string reason)
    {
        using var run = new AgentWorkflowFixture(GoalRequest(BracketGoal()), sealedRulesetId: sealedId);
        using var transport = new AgentRoleCountProducerFixture();
        var classifier = new BracketClassifier(run.Initial.RevisionId, 2);

        var preview = await PreviewAsync(run, transport, classifier);

        Assert.Empty(classifier.Revisions);
        var goal = Assert.Single(preview.Evaluation.Goals);
        Assert.Equal(AgentGoalEvaluationStatus.Unknown, goal.Status);
        Assert.Contains(reason, goal.Reason, StringComparison.Ordinal);
        var measurement = run.State.GoalMeasurements[preview.Candidate.Revision.RevisionId][0];
        Assert.Null(measurement.Evidence);
        Assert.Equal(reason, measurement.OmissionReason);
    }

    [Theory]
    [InlineData(AgentProvider.Spellbook)]
    [InlineData(AgentProvider.Scryfall)]
    public async Task Preview_MissingBracketPermission_OmitsWithoutClassifying(AgentProvider provider)
    {
        var request = GoalRequest(BracketGoal());
        using var run = new AgentWorkflowFixture(request with
        {
            Providers = request.Providers.Where(permission => permission.Provider != provider).ToArray()
        });
        using var transport = new AgentRoleCountProducerFixture();
        var classifier = new BracketClassifier(run.Initial.RevisionId, 2);

        var preview = await PreviewAsync(run, transport, classifier);

        Assert.Empty(classifier.Revisions);
        AssertBracketOmitted(run, preview,
            "Sealed Scryfall and Spellbook CardName permissions are required for bracket classification.");
    }

    [Fact]
    public async Task Preview_ClassifierThrows_ReportsUnknownWithReason()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(BracketGoal()));
        using var transport = new AgentRoleCountProducerFixture();
        var classifier = new BracketClassifier(run.Initial.RevisionId, 2,
            request: _ => throw new InvalidOperationException("Fixture classification failure."));

        var preview = await PreviewAsync(run, transport, classifier);

        Assert.Single(classifier.Revisions);
        AssertBracketOmitted(run, preview, "Commander bracket classification was unavailable.");
    }

    [Fact]
    public async Task Preview_ClassifierReturnsAfterBlockedRequest_ReportsBlockedRequestReason()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(BracketGoal()));
        using var transport = new AgentRoleCountProducerFixture();
        var producer = CreateProducer(run, transport, services =>
            new BracketClassifier(run.Initial.RevisionId, 2, comboDataAvailable: false, request: async token =>
            {
                using var client = services.GetRequiredService<IHttpClientFactory>().CreateClient("commander-spellbook");
                using var response = await client.GetAsync("https://unapproved.example/", token);
            }));

        var preview = await PreviewAsync(run, producer);

        Assert.Empty(transport.Requests);
        AssertBracketOmitted(run, preview, AgentObservationRequestBudget.BlockedRequestReason);
    }

    [Fact]
    public async Task Preview_BracketAndRoleCount_SharesOneObservation()
    {
        using var run = new AgentWorkflowFixture(GoalRequest(BracketGoal(),
            new AgentGoal { Kind = AgentGoalKind.RoleCount, Unit = AgentGoalUnit.Count, Subject = "draw" }));
        using var transport = new AgentRoleCountProducerFixture();

        var preview = await PreviewAsync(run, transport, new BracketClassifier(run.Initial.RevisionId, 2));

        Assert.Equal(1, run.State.GetChargedCost().Observations);
        var measurements = run.State.GoalMeasurements[preview.Candidate.Revision.RevisionId];
        Assert.Equal(2, measurements.Count);
        Assert.All(measurements.Values, measurement => Assert.NotNull(measurement.Evidence));
    }

    [Fact]
    public async Task Analyze_ImportedBracketImprovement_OrdersVersionsByMeasuredFloor()
    {
        using var run = new AgentWorkflowFixture(
            Request(AgentMode.Analyze, Deck(100)) with { Goals = [BracketGoal()] });
        using var transport = new AgentRoleCountProducerFixture();
        var classifier = new BracketClassifier(run.Initial.RevisionId, 2, expectedTarget: 3);
        var workflow = run.WorkflowWithGoalEvidence(CreateProducer(run, transport, classifier));
        var imported = Value(run.Store.ImportAnalyzeVersion(run.RunId, Deck(100, Card(Id(1))), run.Catalog.Names));

        Value(await workflow.MeasureImportAsync(run.RunId, imported.RevisionId, CancellationToken.None));
        var report = Value(workflow.CompareAnalyzeVersions(run.RunId));

        Assert.Equal(2, report.Ranking.Count);
        Assert.Equal(AgentAnalyzeRankingRelation.Ordered, report.Ranking[0].Relation);
        Assert.Equal(imported.RevisionId, Assert.Single(report.Ranking[0].VersionIds));
        Assert.Equal(run.Initial.RevisionId, Assert.Single(report.Ranking[1].VersionIds));
        Assert.Empty(report.Unknowns);
    }

    private static AgentGoal BracketGoal() => new()
    {
        Kind = AgentGoalKind.Bracket,
        Unit = AgentGoalUnit.Count,
        Direction = AgentGoalDirection.Decrease,
        Ceiling = 2
    };

    private static AgentRunInitRequest GoalRequest(params AgentGoal[] goals)
    {
        var request = Request(AgentMode.Tune, Deck(100));
        return request with { Goals = goals, ToolSettings = request.ToolSettings with { Bracket = 4 } };
    }

    private static Task<AgentRevisionPreview> PreviewAsync(
        AgentWorkflowFixture run, AgentRoleCountProducerFixture transport, BracketClassifier classifier) =>
        PreviewAsync(run, CreateProducer(run, transport, classifier));

    private static async Task<AgentRevisionPreview> PreviewAsync(
        AgentWorkflowFixture run, AgentCompositeGoalEvidenceProducer producer)
    {
        var workflow = run.WorkflowWithGoalEvidence(producer);
        return Value(await workflow.PreviewAsync(run.RunId, new AgentRevisionChangeSet
        {
            BaseRevisionId = run.Initial.RevisionId,
            Adds = [Card(Id(4))],
            Removes = [Card(Island)]
        }, baselineEvidence: null, rationale: null, resolveCards: null, CancellationToken.None));
    }

    private static void AssertBracketOmitted(AgentWorkflowFixture run, AgentRevisionPreview preview, string reason)
    {
        var goal = Assert.Single(preview.Evaluation.Goals);
        Assert.Equal(AgentGoalEvaluationStatus.Unknown, goal.Status);
        Assert.Contains(reason, goal.Reason, StringComparison.Ordinal);
        var measurement = run.State.GoalMeasurements[preview.Candidate.Revision.RevisionId][0];
        Assert.Null(measurement.Evidence);
        Assert.Equal(reason, measurement.OmissionReason);
    }

    private static AgentCompositeGoalEvidenceProducer CreateProducer(
        AgentWorkflowFixture run, AgentRoleCountProducerFixture transport, BracketClassifier classifier) =>
        CreateProducer(run, transport, _ => classifier);

    private static AgentCompositeGoalEvidenceProducer CreateProducer(
        AgentWorkflowFixture run, AgentRoleCountProducerFixture transport, Func<IServiceProvider, BracketClassifier> classifier)
    {
        var names = run.Catalog.Names;
        return new AgentCompositeGoalEvidenceProducer(
            transport.Create(run.Store, names), AgentCastabilityProducerFixture.Create(run, transport, names),
            new AgentBracketGoalProducer(transport.DataDir, names, new FixedClock(),
                services => services.AddSingleton<IBracketClassificationService>(classifier)),
            () => transport.CreateTransport(names));
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    internal sealed class BracketClassifier(Guid baseline, int candidateFloor, bool provisional = false,
        bool comboDataAvailable = true, int expectedTarget = 4, Func<CancellationToken, Task>? request = null) : IBracketClassificationService
    {
        public List<Guid> Revisions { get; } = [];

        public async Task<BracketClassificationResult> ClassifyAsync(string deckSource, int? targetBracketNumber,
            string platform, string? deckName, bool declaredExtraTurnPlan, CancellationToken cancellationToken = default)
        {
            Assert.Equal(expectedTarget, targetBracketNumber);
            Assert.Equal(AgentToolOptions.PlatformKey(null), platform);
            Assert.False(declaredExtraTurnPlan);
            var revision = Guid.Parse(deckSource);
            Revisions.Add(revision);
            if (request is not null)
            {
                try
                {
                    await request(cancellationToken);
                }
                catch (HttpRequestException)
                {
                    // Match the classifier's handling of a failed Spellbook request.
                }
            }

            var ruleset = AgentToolOptions.Ruleset;
            var combos = revision == baseline || comboDataAvailable
                ? CommanderComboEvidence.CheckedNone : CommanderComboEvidence.Unavailable;
            var assessment = new CommanderAssessment(ruleset.RulesetId, default, revision == baseline ? 3 : candidateFloor,
                revision != baseline && provisional, [], targetBracketNumber, [], [], [], null,
                CommanderDeckFacts.Create([], ruleset, combos));
            return new BracketClassificationResult(assessment, [], string.Empty, targetBracketNumber, null);
        }

        // Why: the goal producer still classifies by revision id; a typed call here would be a routing regression.
        public Task<BracketClassificationResult> ClassifyLoadedDeckAsync(DeckSourceLoadResult loadedDeck,
            int? targetBracketNumber, string platform, string? deckName, bool declaredExtraTurnPlan,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The bracket goal producer classifies by revision id, not a loaded deck.");
    }
}
