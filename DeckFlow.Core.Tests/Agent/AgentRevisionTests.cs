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
    }

    [Fact]
    public void Apply_StalePreview_Rejects()
    {
        using var run = new Fixture(Deck(102, Card(First), Card(Second)));
        var winner = run.Preview(removes: [Card(First)]);
        var stale = run.Preview(removes: [Card(Second)]);
        Assert.Equal(AgentEvaluationDecision.Accepted, winner.Evaluation.Decision);
        Assert.Equal(winner.Candidate.Revision.RevisionId, run.Apply(winner).CurrentRevisionId);

        var result = run.Workflow.Apply(run.RunId, stale.Id);
        Assert.Equal(AgentErrorCode.StaleRevision, result.Error);
        Assert.Contains("base is no longer", result.Diagnostic!);
        var decision = run.State.Decisions[^1];
        Assert.Equal(AgentOperation.Reject, decision.Operation);
        Assert.Equal(stale.Candidate.Revision.RevisionId, decision.RevisionId);
        Assert.Single(decision.EvidenceHashes);
        Assert.Contains("base is no longer", decision.Rationale!);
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
        using var run = new Fixture(Deck(100, Card(First)), AgentMode.Tune, goals: [Castability()]);
        var prior = run.Evaluate(run.Preview(adds: [Card(Second)], removes: [Card(First)]), 40, 60);
        run.Apply(prior);
        var latest = run.Evaluate(run.Preview(adds: [Card(Third)], removes: [Card(Second)]), 60, 60);

        Assert.Equal(AgentEvaluationDecision.ExplorationOnly, latest.Evaluation.Decision);
        Assert.Contains("No measured improvement", latest.Evaluation.Reason);
        Assert.Equal(AgentErrorCode.RevisionExplorationOnly, run.Workflow.Apply(run.RunId, latest.Id).Error);
        var selected = Value(run.Workflow.Finish(run.RunId));
        Assert.Equal(prior.Candidate.Revision.RevisionId, selected.SelectedRevisionId);
        Assert.Equal(AgentOperation.Finish, run.State.Decisions[^1].Operation);
        Assert.Contains("satisfies the sealed goals", run.State.Decisions[^1].Rationale!);
        Assert.Equal(selected, Value(run.Workflow.Finish(run.RunId)));

        using var satisfied = new Fixture(Deck(100));
        Assert.Equal(satisfied.Initial.RevisionId, Value(satisfied.Workflow.Finish(satisfied.RunId)).SelectedRevisionId);
        Assert.Equal(0, satisfied.State.GetChargedCost().AcceptedRevisions);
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
        Kind = AgentGoalKind.Castability, Unit = AgentGoalUnit.PercentagePoints, Floor = 50
    };

    private static AgentCardQuantity Card(Guid id, int quantity = 1, AgentZone zone = AgentZone.MainDeck) =>
        new() { CardId = id, Quantity = quantity, Zone = zone };

    private static AgentCardQuantity[] Deck(int count, params AgentCardQuantity[] others) =>
        [Card(Commander, zone: AgentZone.CommandZone), Card(Land, count - 1 - others.Sum(card => card.Quantity)), .. others];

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

        internal Fixture(AgentCardQuantity[] entries, AgentMode mode = AgentMode.Trim,
            AgentConstraints? constraints = null, IReadOnlyList<AgentGoal>? goals = null)
        {
            var runId = Id(10);
            RunId = runId.ToString("D");
            Initial = new AgentDeckRevision { RevisionId = Id(11), IntentRevisionId = Id(12), DeckHash = "fixture", Entries = entries, CreatedAt = Now };
            var spec = new AgentRunSpec
            {
                RunId = runId,
                InitialDeckHash = Initial.DeckHash,
                Mode = mode,
                Commanders = [new AgentCommanderSlot { CardId = Commander, Slot = 1 }],
                Pool = new AgentPoolSeal
                {
                    Mode = mode == AgentMode.Trim ? AgentPoolMode.OriginalOnly : AgentPoolMode.AllLegal,
                    OriginalEntries = entries,
                    Entries = entries,
                    RemovalsOnly = mode == AgentMode.Trim,
                    ExplicitUserApproval = mode != AgentMode.Trim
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
            var facts = new Facts();
            Workflow = new AgentRevisionWorkflow(_store, new AgentDeckValidator(facts, facts), new Dictionary<Guid, string>
            {
                [Commander] = "Fixture Commander", [Land] = "Island", [First] = "Fixture First",
                [Second] = "Fixture Second", [Third] = "Fixture Third"
            });
        }

        internal string RunId { get; init; }
        internal AgentDeckRevision Initial { get; init; }
        internal AgentRevisionWorkflow Workflow { get; init; }
        internal FixedClock Clock { get; init; } = new();
        internal AgentRunState State => Value(_store.Open(RunId));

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

    private sealed class Facts : IAgentCommanderFacts, IModularCardLegalityCatalog
    {
        public AgentCommanderFacts? GetFacts(Guid cardId) => cardId == Commander
            ? new AgentCommanderFacts { TypeLine = "Legendary Creature — Human", OracleText = "", Keywords = [], FaceTexts = [] }
            : null;

        public ModularCardLegalityFacts GetFacts(string normalizedCardName) => new()
        {
            ColorIdentity = ["U"],
            IsBanned = false,
            IsSingletonExempt = normalizedCardName == CardNormalizer.Normalize("Island")
        };
    }
}
