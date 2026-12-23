using System.CommandLine;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Dto;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Models;
using DeckFlow.Core.Modular;
using DeckFlow.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent.Fixtures;

internal sealed class AgentAnalyzeCommandFixture : IDisposable
{
    internal const string CommanderName = "Fixture Commander";
    internal const string OtherCommanderName = "Other Commander";
    internal const string ImportedCardName = "Sol Ring";
    private const string PackageCardName = "Wayfarer's Bauble";
    private const string PackageId = "wayfarers-bauble";
    private static readonly Guid PackageCardId = Id(915);

    private readonly string _root = Directory.CreateTempSubdirectory("deckflow-analyze-").FullName;
    private readonly FixedClock _clock = new();
    private readonly Probe _probe = new();
    private readonly AgentRunStore _store;
    private readonly bool _goldfish;
    private readonly RecordingSpellbook _spellbook = new();
    private readonly string? _spellbookProofResponse;
    private readonly IAgentGoalEvidenceProducer? _goalEvidenceProducer;
    private Guid _observingRevisionId;

    internal AgentAnalyzeCommandFixture(bool goldfish = false, int proposals = 12, AgentGoal? goal = null,
        IAgentGoalEvidenceProducer? goalEvidenceProducer = null, bool sealBudgetAtSystemTime = false)
        : this(AgentMode.Analyze, null, goldfish, proposals, goal, goalEvidenceProducer, sealBudgetAtSystemTime)
    {
    }

    internal AgentAnalyzeCommandFixture(AgentMode mode, string? sealedParameterValue, bool goldfish = false,
        int proposals = 12, AgentGoal? goal = null, IAgentGoalEvidenceProducer? goalEvidenceProducer = null,
        bool sealBudgetAtSystemTime = false, int spellbookProofPackageCount = 0, int spellbookWitnessRow = 21)
    {
        _goldfish = goldfish;
        _goalEvidenceProducer = goalEvidenceProducer;
        var entries = goldfish || spellbookProofPackageCount > 0 ? Deck(100, Card(PackageCardId)) : Deck(100);
        var request = Request(AgentMode.Analyze, entries);
        if (mode != AgentMode.Analyze)
        {
            request = Request(mode, entries);
        }
        if (sealedParameterValue is not null)
        {
            request = request with
            {
                ToolSettings = request.ToolSettings with
                {
                    Parameters = new Dictionary<string, string>(request.ToolSettings.Parameters)
                    {
                        ["fixtureParameter"] = sealedParameterValue,
                    },
                },
            };
        }
        if (goldfish)
        {
            request = request with
            {
                Constraints = new AgentConstraints
                {
                    RequiredPackages = [new AgentRequiredPackage { Id = PackageId, Cards = [Card(PackageCardId)] }]
                },
                ToolSettings = request.ToolSettings with
                {
                    Parameters = new Dictionary<string, string>(request.ToolSettings.Parameters)
                    {
                        [AgentGoldfishSettings.PackageParameter] = PackageId,
                        [AgentGoldfishSettings.TrialsParameter] = "2",
                        [AgentGoldfishSettings.MaxTurnParameter] = "2"
                    }
                },
                Providers = request.Providers.Select(permission => permission.Provider == AgentProvider.Scryfall
                    ? permission with { AllowedData = [.. permission.AllowedData, AgentProviderData.CardId] } : permission).ToArray()
            };
        }
        if (spellbookProofPackageCount > 0)
        {
            request = request with
            {
                Constraints = new AgentConstraints
                {
                    RequiredPackages = Enumerable.Range(1, spellbookProofPackageCount).Select(index => new AgentRequiredPackage
                    {
                        Id = $"{PackageId}-{index}",
                        Cards = [Card(PackageCardId)],
                        RequiresSpellbookEvidence = true,
                    }).ToArray(),
                },
            };
            var rows = Enumerable.Range(1, spellbookWitnessRow + 2).Select(index => AgentComboInventoryTests.ProofRow(index,
                index < spellbookWitnessRow ? "Island" : PackageCardName));
            _spellbookProofResponse = AgentComboInventoryTests.ProofResponse(rows);
        }

        if (goal is not null)
        {
            request = request with { Goals = [goal] };
        }
        var spec = Assert.IsType<AgentRunSpec>(Initialize(request, proposals).Spec);
        if (sealBudgetAtSystemTime)
        {
            var budget = spec.Authorization.Budget;
            var startedAt = TimeProvider.System.GetUtcNow().AddMinutes(-1);
            spec = spec with
            {
                Authorization = spec.Authorization with
                {
                    Budget = budget with
                    {
                        StartedAt = startedAt,
                        Deadline = startedAt + budget.Limits.Duration
                    }
                }
            };
        }
        RunId = spec.RunId;
        Initial = new AgentDeckRevision
        {
            RevisionId = Id(910),
            IntentRevisionId = Id(911),
            DeckHash = spec.InitialDeckHash,
            Entries = entries,
            CreatedAt = Now
        };
        var catalog = new AgentRunCardCatalog(AgentRunCardCatalog.BlobKind,
            new Dictionary<Guid, AgentRunCatalogCard>
            {
                [AgentWorkflowFixture.Commander] = CatalogCard(CommanderName) with
                {
                    CommanderFacts = new AgentCommanderFacts
                    {
                        TypeLine = "Legendary Creature — Human",
                        OracleText = "",
                        Keywords = [],
                        FaceTexts = []
                    }
                },
                [Id(912)] = CatalogCard(OtherCommanderName),
                [Island] = CatalogCard("Island", singletonExempt: true),
                [Id(913)] = CatalogCard(ImportedCardName),
                [Id(914)] = CatalogCard("Opt"),
                [PackageCardId] = CatalogCard(PackageCardName)
            });

        _store = new AgentRunStore(_root, _probe, _clock);
        Value(_store.Create(spec, Initial, [JsonSerializer.SerializeToElement(catalog, AgentCommandJson.Stored)]));
    }

    internal Guid RunId { get; }
    internal string DataDirectory => _root;
    internal AgentDeckRevision Initial { get; }
    internal AgentRunState State => Value(_store.Open(RunId.ToString("D")));
    internal JsonElement ReadObservationEvidence(Guid evidenceId)
    {
        var runId = RunId.ToString("D");
        return Assert.Single(State.BlobHashes.Select(hash => Value(_store.ReadBlob(runId, hash))), blob =>
            blob.TryGetProperty("evidenceId", out var id) && id.GetGuid() == evidenceId);
    }

    internal IReadOnlyList<DeckEntry> SpellbookEntries => _spellbook.Entries;
    internal int CategoryExecutions { get; private set; }

    internal int GoldfishExecutions { get; private set; }
    internal static Guid ImportedCardId => Id(913);
    internal static Guid DerivedCardId => Id(914);

    internal void ExhaustObservationBudget()
    {
        var runId = RunId.ToString("D");
        var state = State;
        for (var used = state.GetChargedCost().Observations; used < state.RunSpec.Authorization.Budget.Limits.Observations; used++)
        {
            var reservation = Value(_store.Reserve(runId, AgentOperation.Observe));
            Value(_store.Complete(runId, reservation.ReservationId, AgentReservationStatus.Failed));
        }
    }

    internal Guid RecordGoal(Guid revision, decimal value, int? seed = null, string parameterHash = "role-count-v1")
    {
        var settings = State.RunSpec.ToolSettings;
        return AgentAnalyzeWorkflowFixture.Record(_store, RunId.ToString("D"), ReadRevision(revision),
            new AgentGoalObservation { Value = value }, "role-count",
            settings with
            {
                Seed = seed ?? settings.Seed,
                Parameters = new Dictionary<string, string>(settings.Parameters) { ["goalIndex"] = "0" }
            }, parameterHash);
    }

    internal void RecordGoldfish(Guid revisionId, int successes)
    {
        var state = State;
        Assert.True(AgentGoldfishSettingsValidator.TryValidate(state.RunSpec.ToolSettings,
            state.RunSpec.Constraints.RequiredPackages, out var settings, out _));
        var revision = ReadRevision(revisionId);
        var simulation = AgentAnalyzeWorkflowFixture.Simulate(revision, state.RunSpec.Constraints.RequiredPackages[0], settings!);
        AgentAnalyzeWorkflowFixture.Record(_store, RunId.ToString("D"), revision, simulation with
        {
            AssembledAndCastable = new AgentGoldfishProportion((double)successes / simulation.TrialCount,
                AgentGoldfishInterval.WilsonScore95(successes, simulation.TrialCount))
        }, "goldfish", state.RunSpec.ToolSettings);
    }

    internal async Task<AgentAnalyzeResult> CompareAsync() => Assert.IsType<AgentAnalyzeResult>(
        (await AgentAnalyzeWorkflowFixture.AssertOkAsync(CommandAsync("compare")))
            .GetProperty("data").Deserialize<AgentAnalyzeResult>(AgentCommandJson.Output));

    internal string FullDeckJson() =>
        DeckJson(islandQuantity: _goldfish ? 97 : 98, includePackage: _goldfish);

    internal async Task<Guid> ImportFullVersionAsync()
    {
        var input = FullDeckJson();
        var (code, output) = await ImportAsync(input, Authorize(input));
        Assert.True(code == AgentCommandExitCodes.Ok, output.GetRawText());
        return output.GetProperty("revisionId").GetGuid();
    }

    internal Task<(int Code, JsonElement Output)> PreviewAsync(Guid parent,
        IReadOnlyList<AgentPreviewStrategicAssessment>? strategicAssessments = null) => InvokeAsync(
        JsonSerializer.Serialize(new
        {
            BaseRevisionId = parent,
            Adds = new[] { new { CardId = DerivedCardId, Quantity = 1, Zone = AgentZone.MainDeck } },
            Removes = new[] { new { CardId = Island, Quantity = 1, Zone = AgentZone.MainDeck } },
            StrategicAssessments = strategicAssessments
        }, AgentCommandJson.Output), "preview", RunId.ToString("D"));

    internal Task<(int Code, JsonElement Output)> CommandAsync(string verb, params string[] arguments) =>
        InvokeAsync("", [verb, RunId.ToString("D"), .. arguments]);

    internal AgentDeckRevision ReadRevision(Guid id) => Value(_store.ReadRevision(RunId.ToString("D"), id));

    internal static string DeckJson(string commander = CommanderName, string card = ImportedCardName,
        int islandQuantity = 0, bool includePackage = false)
    {
        var cards = new[] { new { Name = card, Quantity = 1 } }.ToList();
        if (islandQuantity > 0)
        {
            cards.Add(new { Name = "Island", Quantity = islandQuantity });
        }
        if (includePackage)
        {
            cards.Add(new { Name = PackageCardName, Quantity = 1 });
        }

        return JsonSerializer.Serialize(new
        {
            SchemaVersion = 1,
            Commanders = new[] { new { Name = commander, Quantity = 1 } },
            Cards = cards
        }, AgentCommandJson.Output);
    }

    internal string Authorize(string input, Guid? runId = null, string? hash = null) =>
        WriteFile("authorization.json", JsonSerializer.Serialize(new
        {
            SchemaVersion = 1,
            RunId = runId ?? RunId,
            ContentHash = hash ?? Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input)))
        }, AgentCommandJson.Output));

    internal string WriteFile(string name, string contents)
    {
        var path = System.IO.Path.Combine(_root, name);
        File.WriteAllText(path, contents);
        return path;
    }

    internal bool Supervised { get; init; }

    internal Task<(int Code, JsonElement Output)> ImportAsync(string input, string? authorization = null) =>
        authorization is null
            ? InvokeAsync(input, "import", RunId.ToString("D"))
            : InvokeAsync(input, "import", RunId.ToString("D"), "--authorization", authorization);

    internal async Task<Guid> ImportVersionAsync()
    {
        var input = "\uFEFF" + DeckJson(includePackage: _goldfish) + "\r\n";
        var (code, output) = await ImportAsync(input, Authorize(input));
        Assert.True(code == AgentCommandExitCodes.Ok, output.GetRawText());
        return output.GetProperty("revisionId").GetGuid();
    }

    internal Task<(int Code, JsonElement Output)> ObserveAsync(Guid revision, string tool)
    {
        _observingRevisionId = revision;
        return InvokeAsync("", "observe", RunId.ToString("D"), tool, "--revision", revision.ToString("D"));
    }

    private async Task<(int Code, JsonElement Output)> InvokeAsync(string input, params string[] args)
    {
        using var stdin = new StringReader(input);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var root = new RootCommand
        {
            AgentCommands.Build(name => name switch
            {
                "MTG_DATA_DIR" => _root,
                "DECKFLOW_AGENT_SUPERVISED" when Supervised => "1",
                _ => null
            }, stdout, stderr, stdin,
                _clock, _probe, CreateObservation, cardResolutionServices: null,
                goalEvidenceProducerFactory: _goalEvidenceProducer is null ? null : () => _goalEvidenceProducer)
        };
        var code = await AgentToolCommandLine.InvokeAsync(root, ["agent", .. args]);
        Assert.Equal("", stderr.ToString());
        using var json = JsonDocument.Parse(stdout.ToString());
        return (code, json.RootElement.Clone());
    }

    private AgentObservationSession CreateObservation(AgentRunStore store, string runId, string dataDir) =>
        new(store, runId, dataDir, _root, _clock, _ => null, async (invocation, invoke, _, token) =>
        {
            object? data;
            if (invocation.Tool == AgentObservationSession.CommanderCategories)
            {
                CategoryExecutions++;
                data = new CommanderCategoriesData(CommanderName, [], [], 0,
                    new CardDeckTotalsData(0, new Dictionary<string, int>()));
            }
            else if (invocation.Tool == AgentObservationSession.Goldfish)
            {
                GoldfishExecutions++;
                var state = State;
                Assert.True(AgentGoldfishSettingsValidator.TryValidate(state.RunSpec.ToolSettings,
                    state.RunSpec.Constraints.RequiredPackages, out var settings, out var rejection));
                var revision = ReadRevision(_observingRevisionId);
                data = AgentAnalyzeWorkflowFixture.Simulate(revision, state.RunSpec.Constraints.RequiredPackages[0], settings!);
            }
            else
            {
                Assert.Equal("spellbook", invocation.Tool);
                using var services = _spellbookProofResponse is { } response
                    ? AgentComboInventoryTests.CreateSpellbookFixtureHost(_root, invocation.SpellbookProofTargets, response)
                    : new ServiceCollection().AddSingleton<ICommanderSpellbookService>(_spellbook).BuildServiceProvider();
                var outcome = await invoke(services, token);
                Assert.Null(outcome.ErrorMessage);
                data = outcome.Data;
            }

            return new AgentToolEnvelope { Ok = true, Tool = invocation.Tool, KnowledgeSource = "local", Data = data };
        });

    private static AgentRunCatalogCard CatalogCard(string name, bool singletonExempt = false) => new()
    {
        Name = name,
        Legality = new ModularCardLegalityFacts { ColorIdentity = ["U"], IsBanned = false, IsSingletonExempt = singletonExempt }
    };

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class Probe : IAgentRunRootProbe
    {
        /// <inheritdoc />
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }

    private sealed class FixedClock : TimeProvider
    {
        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class RecordingSpellbook : ICommanderSpellbookService
    {
        internal IReadOnlyList<DeckEntry> Entries { get; private set; } = [];

        /// <inheritdoc />
        public Task<CommanderSpellbookResult?> FindCombosAsync(
            IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken = default)
        {
            Entries = entries.ToArray();
            return Task.FromResult<CommanderSpellbookResult?>(new CommanderSpellbookResult([], []));
        }
    }
}
