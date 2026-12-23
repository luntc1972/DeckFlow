using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Commander;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Modular;
using Xunit;

namespace DeckFlow.Core.Tests.Agent.Fixtures;

internal sealed class AgentWorkflowFixture : IDisposable
{
    internal static readonly DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
    internal static readonly Guid Commander = Id(900);
    internal static readonly Guid Island = Id(901);
    private static readonly DateOnly CatalogDate = new(2026, 12, 12);
    private static readonly string Digest = new('a', 64);
    private readonly string _root = Directory.CreateTempSubdirectory("deckflow-workflow-").FullName;
    private readonly FixedClock _clock = new();
    private readonly Probe _probe = new();

    internal TimeProvider Clock => _clock;

    internal AgentWorkflowFixture(AgentRunInitRequest request, int proposals = 12, string? sealedRulesetId = null)
    {
        Spec = Assert.IsType<AgentRunSpec>(Initialize(request, proposals).Spec);
        if (sealedRulesetId is not null)
        {
            Spec = Spec with { ToolSettings = Spec.ToolSettings with { CommanderRulesetId = sealedRulesetId } };
        }

        RunId = Spec.RunId.ToString("D");
        Initial = new AgentDeckRevision
        {
            RevisionId = Id(910),
            IntentRevisionId = Id(911),
            DeckHash = Spec.InitialDeckHash,
            Entries = request.InitialDeck,
            CreatedAt = Now
        };
        var names = request.InitialDeck.Select(card => card.CardId).Concat([Island, Id(1), Id(2), Id(3), Id(4), Id(5)])
            .Distinct().ToDictionary(id => id, id => new AgentRunCatalogCard
            {
                Name = Name(id),
                CommanderFacts = id == AgentWorkflowFixture.Commander ? new AgentCommanderFacts
                {
                    TypeLine = "Legendary Creature — Human",
                    OracleText = "",
                    Keywords = [],
                    FaceTexts = []
                } : null,
                Legality = new ModularCardLegalityFacts { ColorIdentity = ["U"], IsBanned = false, IsSingletonExempt = id == Island }
            });
        Catalog = new AgentCommandCardCatalog(names);
        Store = NewStore();
        Value(Store.Create(Spec, Initial));
    }

    internal string RunId { get; }
    internal AgentRunSpec Spec { get; }
    internal AgentDeckRevision Initial { get; }
    internal AgentCommandCardCatalog Catalog { get; }
    internal AgentRunStore Store { get; private set; }
    internal AgentRunState State => Value(Store.Open(RunId));
    internal string StatePath => System.IO.Path.Combine(_root, "agent-runs", RunId, "state.json");
    internal AgentRevisionWorkflow Workflow => new(Store, new AgentDeckValidator(Catalog, Catalog, ReadCatalog), Catalog.Names);

    internal AgentRevisionWorkflow WorkflowWithGoalEvidence(IAgentGoalEvidenceProducer producer) =>
        new(Store, new AgentDeckValidator(Catalog, Catalog, ReadCatalog), Catalog.Names, producer);

    internal static Guid Id(int value) => new(value, 0, 0, new byte[8]);

    internal static AgentCardQuantity Card(Guid id, int quantity = 1, AgentZone zone = AgentZone.MainDeck) =>
        new() { CardId = id, Quantity = quantity, Zone = zone };

    internal static AgentCardQuantity[] Deck(int count, params AgentCardQuantity[] cards) =>
        [Card(AgentWorkflowFixture.Commander, zone: AgentZone.CommandZone), Card(Island, count - 1 - cards.Sum(card => card.Quantity)), .. cards];

    internal static AgentRunInitRequest Request(AgentMode mode, IReadOnlyList<AgentCardQuantity> entries) => new()
    {
        Initiator = AgentAuthority.User,
        Mode = mode,
        InitialDeckHash = "synthetic-deck-v1",
        InitialDeck = entries,
        Commanders = [new AgentCommanderSlot { CardId = AgentWorkflowFixture.Commander, Slot = 1 }],
        BudgetFilePath = "synthetic-budget.json",
        PoolMode = mode == AgentMode.Trim ? AgentPoolMode.OriginalOnly : AgentPoolMode.AllLegal,
        ApproveAllLegal = mode != AgentMode.Trim,
        KnowledgeSource = AgentProvider.Local,
        Providers =
        [
            new AgentProviderPermission { Provider = AgentProvider.Scryfall, AllowedData = [AgentProviderData.CardName, AgentProviderData.CommanderName] },
            new AgentProviderPermission { Provider = AgentProvider.Spellbook, AllowedData = [AgentProviderData.CardName] }
        ],
        ToolSettings = new AgentToolSettings
        {
            Seed = 7351,
            Parameters = mode == AgentMode.Analyze
                ? new Dictionary<string, string> { ["analyze.maxLineageDepth"] = "4" }
                : new Dictionary<string, string>()
        },
        BatchLimits = new AgentBatchLimits { Adds = mode == AgentMode.Trim ? 0 : 5, Removes = mode == AgentMode.Trim ? 25 : 5 }
    };

    internal static AgentRunInitResult Initialize(AgentRunInitRequest request, int proposals = 12) =>
        AgentRunInitializer.Initialize(request, new BudgetFile(proposals), Now.AddMinutes(-1), () => CommanderRuleset.LoadEmbedded().RulesetId, ReadCatalog);

    internal AgentRevisionPreview Preview(IReadOnlyList<AgentCardQuantity> adds, IReadOnlyList<AgentCardQuantity> removes,
        string? rationale = null) => Value(Propose(adds, removes, rationale));

    internal AgentRunStoreResult<AgentRevisionPreview> Propose(
        IReadOnlyList<AgentCardQuantity> adds, IReadOnlyList<AgentCardQuantity> removes, string? rationale = null) =>
        ProposeFrom(State.CurrentRevisionId, adds, removes, rationale);

    internal AgentRunStoreResult<AgentRevisionPreview> ProposeFrom(Guid baseRevisionId,
        IReadOnlyList<AgentCardQuantity> adds, IReadOnlyList<AgentCardQuantity> removes, string? rationale = null) =>
        Workflow.Preview(RunId, new AgentRevisionChangeSet
        {
            BaseRevisionId = baseRevisionId,
            Adds = adds,
            Removes = removes
        }, baselineEvidence: null, rationale: rationale);

    internal AgentRevisionPreview Evaluate(AgentRevisionPreview preview, AgentRevisionEvidence? before, AgentRevisionEvidence? after) =>
        Value(Workflow.Evaluate(RunId, preview.Id, before, after));

    internal AgentRunState Apply(AgentRevisionPreview preview) => Value(Workflow.Apply(RunId, preview.Id));

    internal AgentRunFinalization Finish() => Value(Workflow.Finish(RunId));

    internal AgentRunOutcome Outcome(AgentComboInventory? inventory = null) => Value(Store.BuildOutcome(RunId, inventory));

    internal void Reopen() => Store = NewStore();

    internal async Task<AgentCommandException> AttemptDiscoveryAsync(Action factoryCalled, Action providerCalled)
    {
        var session = new AgentCommandSession(name => name == "MTG_DATA_DIR" ? _root : null, TextReader.Null, _clock, _probe,
            (store, id, dir) =>
            {
                factoryCalled();
                return new AgentObservationSession(store, id, dir, dir, _clock, _ => null, (_, _, _, _) =>
                {
                    providerCalled();
                    throw new InvalidOperationException("Original-pool-only trim must block discovery.");
                });
            }, cardResolutionServices: null);
        var state = State;
        return await Assert.ThrowsAsync<AgentCommandException>(() => session.ObserveAsync(
            new AgentCommands.Request { RunId = RunId, State = state }, AgentObservationSession.Discover,
            state.CurrentRevisionId, "draw", CancellationToken.None));
    }

    internal JsonElement FinishReport(AgentRunFinalization finalization) =>
        JsonSerializer.SerializeToElement(AgentCommandReport.Finish(Store, State, finalization, Catalog, Now), AgentCommandJson.Output);

    internal AgentRevisionEvidence Measure(AgentDeckRevision revision, decimal value,
        AgentEvidenceStatus status = AgentEvidenceStatus.Available, AgentEvidenceCompleteness completeness = AgentEvidenceCompleteness.Complete) =>
        new()
        {
            Goals = new Dictionary<int, AgentEvidence<AgentGoalObservation>>
            {
                [0] = Evidence(revision, AgentProvider.Local, new AgentGoalObservation { Value = value }) with
                {
                    Status = status,
                    Completeness = completeness
                }
            }
        };

    internal AgentRevisionEvidence WithInventory(AgentDeckRevision revision, AgentComboInventory inventory,
        AgentRevisionEvidence? evidence = null) =>
        (evidence ?? new AgentRevisionEvidence()) with { Packages = Evidence(revision, AgentProvider.Spellbook, inventory) };

    internal AgentComboInventory Inventory(AgentDeckRevision revision, params AgentComboPath[] paths)
    {
        var scoped = paths.Select(path => path with
        {
            Pieces = path.Pieces.Select(piece => piece with
            {
                IsMissing = !revision.Entries.Any(card =>
                    card.CardId == piece.CardId && card.Zone == piece.DeckZone && card.Quantity >= piece.Quantity)
            }).ToArray()
        }).ToArray();
        var included = scoped.Where(path => path.Pieces.All(piece => !piece.IsMissing)).ToArray();
        var almost = scoped.Except(included).ToArray();
        return AgentComboInventory.Build(Evidence(revision, AgentProvider.Spellbook, new object()), Spec,
            revision.Entries, included, almost, new SpellbookResultTruncation
            {
                IncludedTotal = included.Length,
                IncludedReturned = included.Length,
                AlmostTotal = almost.Length,
                AlmostReturned = almost.Length
            });
    }

    internal static AgentComboPath Path(string id, string group, string result, params AgentCardQuantity[] cards) => new()
    {
        Id = id,
        Groups = [group],
        Results = [result],
        Pieces = cards.Select(card => new AgentComboPiece
        {
            Name = Name(card.CardId),
            CardId = card.CardId,
            Quantity = card.Quantity,
            DeckZone = card.Zone
        }).ToArray()
    };

    internal static T Value<T>(AgentRunStoreResult<T> result)
    {
        Assert.True(result.Error is null, $"{result.Error}: {result.Diagnostic}");
        return Assert.IsType<T>(result.Value);
    }

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private AgentRunStore NewStore() => new(_root, _probe, _clock);

    private AgentEvidence<T> Evidence<T>(AgentDeckRevision revision, AgentProvider provider, T result) => new()
    {
        EvidenceId = revision.RevisionId,
        Tool = provider == AgentProvider.Spellbook ? "synthetic-spellbook" : "synthetic-role-measurement",
        Provider = provider,
        DeckRevisionId = revision.RevisionId,
        IntentRevisionId = revision.IntentRevisionId,
        ParameterHash = "synthetic-parameters-v1",
        Settings = Spec.ToolSettings,
        SolverVersion = "synthetic-solver-v1",
        ObservedAt = Now,
        Fingerprint = new AgentSourceFingerprint { Source = "fixture", LocalContentHash = Digest, LocalVersion = "v1" },
        Status = AgentEvidenceStatus.Available,
        Freshness = AgentEvidenceFreshness.Fresh,
        Completeness = AgentEvidenceCompleteness.Complete,
        Result = result
    };

    private static string Name(Guid id) => id == Island ? "Island" : $"Synthetic {id:D}";

    private static AgentGameChangerList? ReadCatalog() =>
        AgentGameChangerList.TryCreate(CatalogDate, [Name(Id(1)), Name(Id(2)), Name(Id(3))]);

    private sealed class Probe : IAgentRunRootProbe
    {
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class BudgetFile(int proposals) : IAgentUserBudgetFiles
    {
        public AgentUserBudgetFile Read(string path) => new()
        {
            ContentHash = Digest,
            Limits = new AgentBudget { Observations = 10, Proposals = proposals, AcceptedRevisions = 6, Duration = TimeSpan.FromMinutes(10) }
        };
    }
}
