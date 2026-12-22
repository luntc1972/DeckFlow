using System.Text.Json;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Modular;
using DeckFlow.Core.Normalization;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

internal sealed class AgentRunReaderFixture : IDisposable
{
    internal static readonly Guid Commander = Id(1);
    internal static readonly Guid Land = Id(2);
    internal static readonly Guid First = Id(3);
    internal static readonly Guid Second = Id(4);
    internal static readonly Guid Third = Id(5);
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    private readonly FixedClock _clock = new();
    private readonly AgentRevisionWorkflow _workflow;

    private readonly AgentRunStore _store;
    private static readonly DateOnly EffectiveDate = new(2026, 12, 12);
    private static readonly AgentGameChangerList GameChangers =
        AgentGameChangerList.TryCreate(EffectiveDate, ["Fixture First", "Fixture Second", "Fixture Third"])!;

    internal AgentRunReaderFixture(AgentCardQuantity[] entries, AgentMode mode = AgentMode.Trim,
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
            Commanders = [new AgentCommanderSlot { CardId = Commander, Slot = 1 }],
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
        _store = new AgentRunStore(Root, new Probe(), _clock);
        var names = new Dictionary<Guid, string>
        {
            [Commander] = "Fixture Commander",
            [Land] = "Island",
            [First] = "Fixture First",
            [Second] = "Fixture Second",
            [Third] = "Fixture Third"
        };
        var catalog = new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind,
            names.ToDictionary(entry => entry.Key, entry => new AgentRunCatalogCard { Name = entry.Value }));
        Value(_store.Create(spec, Initial, [JsonSerializer.SerializeToElement(catalog, AgentRunStore.JsonOptions)]));
        var facts = new Facts(thirdIllegal);
        _workflow = new AgentRevisionWorkflow(_store, new AgentDeckValidator(facts, facts, () => GameChangers), names);
    }

    internal string Root { get; } = Directory.CreateTempSubdirectory("deckflow-reader-revisions-").FullName;
    internal string RunId { get; }
    internal Guid RunGuid => Guid.Parse(RunId);
    internal string RunDirectory => Path.Combine(Root, "agent-runs", RunId);
    internal AgentDeckRevision Initial { get; }
    internal AgentRunState State => Value(_store.Open(RunId));

    internal AgentRunStoreReader CreateReader(AgentRunRootVolume volume = AgentRunRootVolume.LocalFixedNtfs) =>
        new(Root, new Probe(volume), _clock);

    internal AgentRevisionPreview Preview(IReadOnlyList<AgentCardQuantity>? adds = null, IReadOnlyList<AgentCardQuantity>? removes = null) =>
        Value(_workflow.Preview(RunId, new AgentRevisionChangeSet { BaseRevisionId = State.CurrentRevisionId, Adds = adds ?? [], Removes = removes ?? [] }));

    internal void AdvanceClock() => _clock.UtcNow = _clock.UtcNow.AddSeconds(1);

    internal AgentRevisionPreview Evaluate(AgentRevisionPreview preview, decimal before, decimal after) =>
        Value(_workflow.Evaluate(RunId, preview.Id, Evidence(preview.Baseline.Revision, before),
            Evidence(preview.Candidate.Revision, after)));

    internal AgentRunState Rollback() => Value(_store.Rollback(RunId, State.CurrentRevisionId));

    internal AgentRunState Apply(AgentRevisionPreview preview) => Value(_workflow.Apply(RunId, preview.Id));

    internal AgentRunState Reject(string previewId, string rationale) => Value(_workflow.Reject(RunId, previewId, rationale));

    internal AgentRunFinalization Finish() => Value(_workflow.Finish(RunId));

    internal void SaveLegacy(AgentRunState state) => Value(_store.Save(state));

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(Root, recursive: true);

    private static T Value<T>(AgentRunStoreResult<T> result) where T : class
    {
        Assert.Null(result.Error);
        return Assert.IsType<T>(result.Value);
    }

    private static Guid Id(int value) => new(value, 0, 0, new byte[8]);

    internal static AgentCardQuantity Card(Guid id, int quantity = 1, AgentZone zone = AgentZone.MainDeck) =>
        new() { CardId = id, Quantity = quantity, Zone = zone };

    internal static AgentCardQuantity[] Deck(int count, params AgentCardQuantity[] others) =>
        [Card(Commander, zone: AgentZone.CommandZone), Card(Land, count - 1 - others.Sum(card => card.Quantity)), .. others];

    private static AgentRevisionEvidence Evidence(AgentDeckRevision revision, decimal value) => new()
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
                Fingerprint = new AgentSourceFingerprint { Source = "fixture", LocalContentHash = "snapshot" },
                Status = AgentEvidenceStatus.Available,
                Freshness = AgentEvidenceFreshness.Fresh,
                Completeness = AgentEvidenceCompleteness.Complete,
                Result = new AgentGoalObservation { Value = value }
            }
        }
    };

    private sealed class Probe(AgentRunRootVolume volume = AgentRunRootVolume.LocalFixedNtfs) : IAgentRunRootProbe
    {
        public AgentRunRootVolume GetVolume(string fullPath) => volume;
    }

    private sealed class FixedClock : TimeProvider
    {
        internal DateTimeOffset UtcNow { get; set; } = Now;

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    private sealed class Facts(bool thirdIllegal) : IAgentCommanderFacts, IModularCardLegalityCatalog
    {
        public AgentCommanderFacts? GetFacts(Guid cardId) => cardId == Commander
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

}
