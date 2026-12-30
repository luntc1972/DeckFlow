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
    private readonly bool _ownsRoot;
    private readonly AgentRevisionWorkflow _workflow;
    private readonly IReadOnlyDictionary<Guid, string> _names;
    private readonly bool _thirdIllegal;

    private readonly AgentRunStore _store;
    private static readonly DateOnly EffectiveDate = new(2026, 12, 12);
    private static readonly AgentGameChangerList GameChangers =
        AgentGameChangerList.TryCreate(EffectiveDate, ["Fixture First", "Fixture Second", "Fixture Third"])!;

    internal AgentRunReaderFixture(AgentCardQuantity[] entries, AgentMode mode = AgentMode.Trim,
        AgentConstraints? constraints = null, IReadOnlyList<AgentGoal>? goals = null, bool thirdIllegal = false,
        DateTimeOffset? startTime = null, string? root = null, Guid? runId = null, bool withMeasuredGoal = false,
        bool storeCardFacts = false)
    {
        _ownsRoot = root is null;
        Root = root ?? Directory.CreateTempSubdirectory("deckflow-reader-revisions-").FullName;
        var id = runId ?? Id(10);
        var now = startTime ?? Now;
        _clock.UtcNow = now;
        RunId = id.ToString("D");
        Initial = new AgentDeckRevision { RevisionId = Id(11), IntentRevisionId = Id(12), DeckHash = "fixture", Entries = entries, CreatedAt = now };
        var spec = new AgentRunSpec
        {
            RunId = id,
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
                GameChangerCatalogSha256 = GameChangers.Sha256,
                Parameters = mode == AgentMode.Analyze
                    ? new Dictionary<string, string> { [AgentToolSettings.AnalyzeMaxLineageDepth] = "4" }
                    : new Dictionary<string, string>()
            },
            Goals = withMeasuredGoal
                ?
                [
                    new AgentGoal { Kind = AgentGoalKind.StrategicAssessment },
                    new AgentGoal { Kind = AgentGoalKind.RoleCount, Unit = AgentGoalUnit.Count, Subject = "draw" }
                ]
                : goals ?? [],
            Constraints = constraints ?? new AgentConstraints(),
            Authorization = new AgentRunAuthorization
            {
                AuthorizedBy = AgentAuthority.User,
                RunFamilyId = id,
                InputHash = Initial.DeckHash,
                Mode = mode,
                Budget = new AgentBudgetSeal
                {
                    StartedAt = now.AddMinutes(-1),
                    Deadline = now.AddMinutes(9),
                    Limits = new AgentBudget { Observations = 10, Proposals = 12, AcceptedRevisions = 6, Duration = TimeSpan.FromMinutes(10) }
                },
                BatchLimits = new AgentBatchLimits { Adds = mode == AgentMode.Trim ? 0 : 5, Removes = 15 }
            }
        };
        _store = new AgentRunStore(Root, new Probe(), _clock);
        _thirdIllegal = thirdIllegal;
        _names = new Dictionary<Guid, string>
        {
            [Commander] = "Fixture Commander",
            [Land] = "Island",
            [First] = "Fixture First",
            [Second] = "Fixture Second",
            [Third] = "Fixture Third"
        };
        // Why: A real CLI process validates from the stored catalog instead of the fixture's in-memory facts.
        var facts = storeCardFacts ? new Facts(thirdIllegal) : null;
        var catalog = new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind,
            _names.ToDictionary(entry => entry.Key, entry => new AgentRunCatalogCard
            {
                Name = entry.Value,
                Legality = facts?.GetFacts(CardNormalizer.Normalize(entry.Value)),
                CommanderFacts = facts?.GetFacts(entry.Key)
            }));
        Value(_store.Create(spec, Initial, [JsonSerializer.SerializeToElement(catalog, AgentRunStore.JsonOptions)]));
        _workflow = CreateWorkflow();
    }

    private AgentRunReaderFixture(AgentRunReaderFixture existing)
    {
        Root = existing.Root;
        RunId = existing.RunId;
        Initial = existing.Initial;
        _clock.UtcNow = existing._clock.UtcNow;
        _names = existing._names;
        _thirdIllegal = existing._thirdIllegal;
        _store = new AgentRunStore(Root, new Probe(), _clock);
        _workflow = CreateWorkflow();
    }

    internal AgentRunReaderFixture Reopen() => new(this);

    private AgentRevisionWorkflow CreateWorkflow(IAgentGoalEvidenceProducer? producer = null)
    {
        var facts = new Facts(_thirdIllegal);
        return new AgentRevisionWorkflow(_store, new AgentDeckValidator(facts, facts, () => GameChangers), _names, producer);
    }

    internal string Root { get; }
    internal string RunId { get; }
    internal Guid RunGuid => Guid.Parse(RunId);
    internal string RunDirectory => Path.Combine(Root, "agent-runs", RunId);
    internal AgentDeckRevision Initial { get; }
    internal AgentRunState State => Value(_store.Open(RunId));

    internal AgentRunStoreReader CreateReader(AgentRunRootVolume volume = AgentRunRootVolume.LocalFixedNtfs) =>
        new(Root, new Probe(volume), _clock);

    internal AgentDeckRevision ImportAnalyzeVersion(IReadOnlyList<AgentCardQuantity> entries) =>
        Value(_store.ImportAnalyzeVersion(RunId, entries, _names));

    internal AgentRevisionPreview Preview(IReadOnlyList<AgentCardQuantity>? adds = null,
        IReadOnlyList<AgentCardQuantity>? removes = null, string? rationale = null, Guid? baseRevisionId = null) =>
        Value(_workflow.Preview(RunId, new AgentRevisionChangeSet { BaseRevisionId = baseRevisionId ?? State.CurrentRevisionId, Adds = adds ?? [], Removes = removes ?? [] },
            baselineEvidence: null, rationale: rationale));

    internal async Task<AgentRevisionPreview> PreviewAsync(IReadOnlyList<AgentCardQuantity>? adds = null,
        IReadOnlyList<AgentCardQuantity>? removes = null, Guid? baseRevisionId = null,
        IReadOnlyList<AgentPreviewStrategicAssessment>? assessments = null, IAgentGoalEvidenceProducer? producer = null)
    {
        var workflow = producer is null ? _workflow : CreateWorkflow(producer);
        var changes = new AgentRevisionChangeSet
        {
            BaseRevisionId = baseRevisionId ?? State.CurrentRevisionId,
            Adds = adds ?? [],
            Removes = removes ?? []
        };
        return Value(await workflow.PreviewAsync(RunId, changes, baselineEvidence: null, rationale: null,
            resolveCards: null, strategicAssessments: assessments));
    }

    internal void AdvancePastDeadline() => _clock.UtcNow = State.RunSpec.Authorization.Budget.Deadline.AddSeconds(1);

    internal void AdvanceClock() => _clock.UtcNow = _clock.UtcNow.AddSeconds(1);

    internal AgentRevisionPreview Evaluate(AgentRevisionPreview preview, decimal before, decimal after,
        DateTimeOffset? observedAt = null) =>
        Value(_workflow.Evaluate(RunId, preview.Id, Evidence(preview.Baseline.Revision, before, observedAt),
            Evidence(preview.Candidate.Revision, after, observedAt)));

    internal AgentRevisionPreview Evaluate(AgentRevisionPreview preview, AgentRevisionEvidence? baselineEvidence,
        AgentRevisionEvidence? candidateEvidence) =>
        Value(_workflow.Evaluate(RunId, preview.Id, baselineEvidence, candidateEvidence));

    internal AgentRunState Rollback() => Value(_store.Rollback(RunId, State.CurrentRevisionId));

    internal AgentRunState Apply(AgentRevisionPreview preview) => Value(TryApply(preview));

    internal AgentRunStoreResult<AgentRunState> TryApply(AgentRevisionPreview preview, string? expectedPreviewHash = null) =>
        _workflow.Apply(RunId, preview.Id, expectedPreviewHash);

    internal AgentRunState Reject(string previewId, string rationale) => Value(TryReject(previewId, rationale));

    internal AgentRunStoreResult<AgentRunState> TryReject(string previewId, string rationale, string? expectedPreviewHash = null) =>
        _workflow.Reject(RunId, previewId, rationale, expectedPreviewHash);

    internal AgentRunStore Store => _store;

    internal void WriteNullGoalRecord(string collection, Guid revisionId, int goalIndex)
    {
        RewriteStatePayload(payload =>
        {
            var records = payload[collection] ??= new System.Text.Json.Nodes.JsonObject();
            var goals = records[revisionId.ToString("D")] ??= new System.Text.Json.Nodes.JsonObject();
            goals[goalIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)] = null;
        });
    }

    private void RewriteStatePayload(Action<System.Text.Json.Nodes.JsonNode> rewrite)
    {
        var path = Path.Combine(RunDirectory, AgentRunStore.StateFileName);
        var envelope = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllBytes(path))!;
        var payload = envelope["payload"]!;
        rewrite(payload);
        envelope["sha256"] = AgentHash.Sha256(AgentRunStore.Canonicalize(JsonSerializer.SerializeToElement(payload)));
        File.WriteAllText(path, envelope.ToJsonString());
    }

    internal AgentRunFinalization Finish() => Value(_workflow.Finish(RunId));

    internal void SaveLegacy(AgentRunState state) => Value(_store.Save(state));

    /// <inheritdoc />
    public void Dispose()
    {
        if (_ownsRoot)
        {
            Directory.Delete(Root, recursive: true);
        }
    }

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

    private static AgentRevisionEvidence Evidence(AgentDeckRevision revision, decimal value, DateTimeOffset? observedAt) => new()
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
                ObservedAt = observedAt ?? Now,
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
