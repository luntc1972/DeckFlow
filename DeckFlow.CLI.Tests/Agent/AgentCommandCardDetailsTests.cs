using System.CommandLine;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Modular;
using Microsoft.Extensions.DependencyInjection;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentWorkflowFixture;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Tests card details across the CLI and the run store.</summary>
public sealed class AgentCommandCardDetailsTests
{
    private static readonly Guid CommanderId = Fixtures.AgentWorkflowFixture.Commander;
    private static readonly Guid Added = Id(902);
    private static readonly Guid Missing = Id(903);
    private static readonly Guid Transform = Id(904);
    private static readonly Guid Modal = Id(905);
    private static readonly Guid Split = Id(906);
    private static readonly Guid Adventure = Id(907);

    /// <summary>Checks stored display data, including absent facts and both mana cost representations.</summary>
    [Fact]
    public async Task Init_VerifiedAndMissingFacts_StoresCardDetails()
    {
        using var run = new Run();
        var state = await run.InitAsync(withCategories: true, includeLayouts: true);
        var blob = run.ReadInitialCatalog(state).Blob;
        var catalog = Assert.IsType<AgentRunCardCatalog>(AgentRunCardCatalog.TryRead(blob));

        Assert.False(Assert.IsType<AgentRunCardDetails>(catalog.CardDetails).CategoryDataAvailable);
        AssertDetails(CommanderId, "Legendary Creature — Human", "{2}{W/U}");
        AssertDetails(Island, "Basic Land — Island", "");
        AssertDetails(Transform, "Creature — Human // Creature — Werewolf", "{1}{R}");
        AssertDetails(Modal, "Sorcery // Land", "{2}{U}");
        AssertDetails(Split, "Instant // Instant", "{1}{R} // {2}{U}");
        AssertDetails(Adventure, "Creature — Human // Instant — Adventure", "{1}{R} // {2}{U}");
        AssertDetails(Missing, null, null);
        var storedCards = blob.GetProperty("cards");
        Assert.Equal("", storedCards.GetProperty(Island.ToString("D")).GetProperty("manaCost").GetString());
        Assert.False(storedCards.GetProperty(Missing.ToString("D")).TryGetProperty("manaCost", out _));
        Assert.Null(catalog.Cards[Missing].ManaCost);
        Assert.Equal("Missing Card", catalog.Cards[Missing].Name);
        Assert.Equal(new[] { "Commander Category" }, catalog.Cards[CommanderId].Categories);
        Assert.Equal(new[] { "Owner Category" }, catalog.Cards[Missing].Categories);
        Assert.Null(catalog.Cards[Island].Categories);
        Assert.Null(catalog.Cards[CommanderId].Roles);

        var legacy = Assert.IsType<LegacyCatalog>(blob.Deserialize<LegacyCatalog>(AgentCommandJson.Stored));
        Assert.Equal(AgentRunCardCatalog.BlobKind, legacy.Kind);
        Assert.Equal(catalog.Cards[CommanderId].Name, legacy.Cards[CommanderId].Name);
        Assert.NotNull(legacy.Cards[CommanderId].Legality);
        var legacyBlob = JsonSerializer.SerializeToElement(legacy, AgentCommandJson.Stored);
        var reopened = Assert.IsType<AgentRunCardCatalog>(AgentRunCardCatalog.TryRead(legacyBlob));
        Assert.Null(reopened.CardDetails);
        Assert.Null(reopened.Cards[CommanderId].TypeLine);
        Assert.Equal(legacy.Cards[CommanderId].Name, reopened.Cards[CommanderId].Name);

        void AssertDetails(Guid id, string? typeLine, string? manaCost)
        {
            var card = catalog.Cards[id];
            Assert.Equal(typeLine, card.TypeLine);
            Assert.Equal(manaCost, card.ManaCost);
        }
    }

    /// <summary>Checks that owner categories do not affect authorization, legality, or measured goals.</summary>
    [Fact]
    public async Task Preview_WithAndWithoutOwnerCategories_PreservesValidationAndGoal()
    {
        using var run = new Run();
        var categorized = await run.InitAsync(withCategories: true);
        var plain = await run.InitAsync(withCategories: false);

        Assert.Equal(categorized.RunSpec.InitialDeckHash, plain.RunSpec.InitialDeckHash);
        Assert.Equal(Authorization(categorized), Authorization(plain));
        Assert.NotEqual(run.ReadInitialCatalog(categorized).Hash, run.ReadInitialCatalog(plain).Hash);

        var withCategories = await run.PreviewAsync(categorized);
        var withoutCategories = await run.PreviewAsync(plain);
        Assert.NotEqual(AgentDeckValidationStatus.BlockedUnknown, withCategories.Candidate.Validation.Status);
        Assert.Equal(JsonSerializer.Serialize(withCategories.Candidate.Validation),
            JsonSerializer.Serialize(withoutCategories.Candidate.Validation));

        var measured = Assert.IsType<AgentMeasuredCriterion>(Assert.Single(withCategories.Evaluation.Goals).Measurement);
        Assert.Equal<decimal?>(100, measured.Before);
        Assert.Equal<decimal?>(99, measured.After);
        Assert.Equal(JsonSerializer.Serialize(withCategories.Evaluation.Goals),
            JsonSerializer.Serialize(withoutCategories.Evaluation.Goals));

        static string Authorization(AgentRunState state)
        {
            var seal = state.RunSpec.Authorization;
            return JsonSerializer.Serialize(seal with
            {
                RunFamilyId = Guid.Empty,
                Budget = seal.Budget with { StartedAt = default, Deadline = default }
            });
        }
    }

    /// <summary>Checks that stored type line and mana cost do not affect validation or measured goals.</summary>
    [Fact]
    public async Task Preview_WithAndWithoutTypeLineAndManaCost_PreservesValidationAndGoal()
    {
        using var withDetails = new Run();
        using var withoutDetails = new Run(omitCommanderDisplayFacts: true);
        var detailedRun = await withDetails.InitAsync(withCategories: false);
        var plainRun = await withoutDetails.InitAsync(withCategories: false);

        var detailedCatalog = Assert.IsType<AgentRunCardCatalog>(
            AgentRunCardCatalog.TryRead(withDetails.ReadInitialCatalog(detailedRun).Blob));
        var plainCatalog = Assert.IsType<AgentRunCardCatalog>(
            AgentRunCardCatalog.TryRead(withoutDetails.ReadInitialCatalog(plainRun).Blob));
        var detailedCommander = detailedCatalog.Cards[CommanderId];
        Assert.NotNull(detailedCommander.TypeLine);
        Assert.NotNull(detailedCommander.ManaCost);
        Assert.Equal(JsonSerializer.Serialize(detailedCommander with { TypeLine = null, ManaCost = null }),
            JsonSerializer.Serialize(plainCatalog.Cards[CommanderId]));

        var detailedPreview = await withDetails.PreviewAsync(detailedRun);
        var plainPreview = await withoutDetails.PreviewAsync(plainRun);
        Assert.NotEqual(AgentDeckValidationStatus.BlockedUnknown, detailedPreview.Candidate.Validation.Status);
        Assert.Equal(JsonSerializer.Serialize(detailedPreview.Candidate.Validation),
            JsonSerializer.Serialize(plainPreview.Candidate.Validation));

        var measured = Assert.IsType<AgentMeasuredCriterion>(Assert.Single(detailedPreview.Evaluation.Goals).Measurement);
        Assert.Equal<decimal?>(100, measured.Before);
        Assert.Equal<decimal?>(99, measured.After);
        Assert.Equal(JsonSerializer.Serialize(detailedPreview.Evaluation.Goals),
            JsonSerializer.Serialize(plainPreview.Evaluation.Goals));
    }

    /// <summary>Checks that preview extensions store verified facts and omit the initial marker.</summary>
    [Fact]
    public async Task Preview_NewCard_StoresDetailsWithoutMarkerOrCategories()
    {
        using var run = new Run();
        var initial = await run.InitAsync(withCategories: true);
        await run.PreviewAsync(initial, Added);
        var state = run.Open(initial.RunSpec.RunId);
        var blob = run.ReadBlob(state, Assert.Single(state.CatalogExtensionHashes));

        Assert.False(blob.TryGetProperty("cardDetails", out _));
        var extension = Assert.IsType<AgentRunCardCatalog>(AgentRunCardCatalog.TryRead(blob));
        var card = Assert.Single(extension.Cards).Value;
        Assert.Equal("Artifact", card.TypeLine);
        Assert.Equal("{1}", card.ManaCost);
        Assert.Null(card.Categories);
    }

    private sealed record LegacyCatalog(string Kind, IReadOnlyDictionary<Guid, LegacyCard> Cards);

    private sealed record LegacyCard(string Name, AgentCommanderFacts? CommanderFacts, ModularCardLegalityFacts? Legality);

    private sealed class Run(bool omitCommanderDisplayFacts = false) : IDisposable, IAgentRunRootProbe, IAgentCommanderFacts, IAgentCardFacts
    {
        private readonly string _root = Directory.CreateTempSubdirectory("deckflow-card-details-").FullName;

        private static readonly AgentCardFacts[] Cards =
        [
            Facts(CommanderId, "Fixture Commander", "Legendary Creature — Human", "{2}{W/U}"),
            Facts(Island, "Island", "Basic Land — Island", ""),
            Facts(Transform, "Human // Werewolf", "Creature — Human // Creature — Werewolf", null, "{1}{R}"),
            Facts(Modal, "Spell // Land", "Sorcery // Land", null, "{2}{U}"),
            Facts(Split, "Fire // Water", "Instant // Instant", "{1}{R} // {2}{U}", "{1}{R}"),
            Facts(Adventure, "Creature // Adventure", "Creature — Human // Instant — Adventure", "{1}{R} // {2}{U}", "{1}{R}"),
            Facts(Added, "Added Artifact", "Artifact", "{1}")
        ];

        private AgentRunStore Store => new(_root, this, TimeProvider.System);

        internal async Task<AgentRunState> InitAsync(bool withCategories, bool includeLayouts = false)
        {
            var deck = new List<AgentCardQuantity>
            {
                Card(CommanderId, zone: AgentZone.CommandZone),
                Card(Island, includeLayouts ? 94 : 99)
            };
            if (includeLayouts)
            {
                deck.AddRange([Card(Transform), Card(Modal), Card(Split), Card(Adventure), Card(Missing)]);
            }

            var identities = Cards.Where(card => deck.Any(entry => entry.CardId == card.CardId))
                .ToDictionary(card => card.CardId, card => new AgentCommandRunSpec.CardIdentity
                {
                    Name = card.Name,
                    Categories = withCategories && card.CardId == CommanderId ? ["Commander Category"] : null
                });
            if (includeLayouts)
            {
                identities.Add(Missing, new() { Name = "Missing Card", Categories = ["Owner Category"] });
            }

            var spec = new AgentCommandRunSpec
            {
                SchemaVersion = 1,
                Mode = AgentMode.Tune,
                PoolMode = AgentPoolMode.ApprovedList,
                ApprovedPool = [.. deck.Where(card => card.Zone == AgentZone.MainDeck), Card(Added)],
                Commanders = [new AgentCommanderSlot { CardId = CommanderId, Slot = 1 }],
                InitialDeck = deck,
                Goals = [new AgentGoal
                {
                    Kind = AgentGoalKind.DeckCount, Unit = AgentGoalUnit.Count, Direction = AgentGoalDirection.Decrease
                }],
                KnowledgeSource = AgentProvider.Local,
                Providers = [new AgentProviderPermission
                {
                    Provider = AgentProvider.Scryfall, AllowedData = [AgentProviderData.CardId, AgentProviderData.CardName]
                }],
                CanonicalCards = identities
            };

            var specPath = System.IO.Path.Combine(_root, "spec.json");
            var budgetPath = System.IO.Path.Combine(_root, "budget.json");
            await File.WriteAllTextAsync(specPath, JsonSerializer.Serialize(spec, AgentCommandJson.Output));
            await File.WriteAllTextAsync(budgetPath, """{"observations":10,"proposals":10,"acceptedRevisions":6,"durationMinutes":20}""");
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            var root = new RootCommand
            {
                AgentCommands.Build(GetEnvironment, stdout, stderr, TextReader.Null, rootProbe: this,
                    cardResolutionServices: BuildServices)
            };
            var exit = await AgentToolCommandLine.InvokeAsync(root, ["agent", "init", specPath, budgetPath]);
            Assert.True(exit == 0, stdout.ToString());
            using var json = JsonDocument.Parse(stdout.ToString());
            return Open(json.RootElement.GetProperty("runId").GetGuid());
        }

        internal async Task<AgentRevisionPreview> PreviewAsync(AgentRunState state, Guid? add = null)
        {
            var runId = state.RunSpec.RunId.ToString("D");
            using var input = new StringReader(JsonSerializer.Serialize(new
            {
                BaseRevisionId = state.CurrentRevisionId,
                Adds = add is Guid id ? new[] { Card(id) } : [],
                Removes = new[] { Card(Island) }
            }, AgentCommandJson.Output));
            var request = new AgentCommands.Request { RunId = runId, State = state };
            var session = new AgentCommandSession(GetEnvironment, input, TimeProvider.System, this,
                observationFactory: null, unbudgetedCardResolutionServices: BuildServices);
            await session.PreviewAsync(request, CancellationToken.None);
            var saved = Open(state.RunSpec.RunId);
            var blob = ReadBlob(saved, saved.RevisionPreviews[request.PreviewId!]);
            return Assert.IsType<AgentRevisionPreview>(blob.Deserialize<AgentRevisionPreview>(AgentCommandJson.Stored));
        }

        internal AgentRunState Open(Guid id) => Assert.IsType<AgentRunState>(Store.Open(id.ToString("D")).Value);

        internal (string Hash, JsonElement Blob) ReadInitialCatalog(AgentRunState state) =>
            Assert.Single(state.BlobHashes.Select(hash => (Hash: hash, Blob: ReadBlob(state, hash))),
                item => item.Blob.TryGetProperty("kind", out var kind)
                    && kind.GetString() == AgentRunCardCatalog.BlobKind);

        internal JsonElement ReadBlob(AgentRunState state, string hash)
        {
            var result = Store.ReadBlob(state.RunSpec.RunId.ToString("D"), hash);
            Assert.Null(result.Error);
            return result.Value;
        }

        private string? GetEnvironment(string name) => name == "MTG_DATA_DIR" ? _root : null;

        private ServiceProvider BuildServices() => new ServiceCollection()
            .AddSingleton<IAgentCommanderFacts>(this)
            .AddSingleton<IAgentCardFacts>(this)
            .BuildServiceProvider();

        private static AgentCardFacts Facts(Guid id, string name, string typeLine, string? manaCost, string? firstFace = null) => new()
        {
            CardId = id,
            Name = name,
            TypeLine = typeLine,
            ManaCost = manaCost,
            OracleText = "",
            ColorIdentity = id == CommanderId ? ["W", "U"] : [],
            Legalities = new Dictionary<string, string> { ["commander"] = "legal" },
            Faces = firstFace is null ? null : [new AgentCardFaceFacts { Name = name, ManaCost = firstFace }]
        };

        AgentCommanderFacts? IAgentCommanderFacts.GetFacts(Guid cardId) =>
            cardId == CommanderId
                ? new() { TypeLine = Cards[0].TypeLine, OracleText = "", Keywords = [], FaceTexts = [] }
                : null;

        Task<IReadOnlyList<AgentCardFacts>?> IAgentCardFacts.ResolveAsync(
            IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AgentCardFacts>?>(Cards.Where(card => ids.Contains(card.CardId))
                .Select(card => omitCommanderDisplayFacts && card.CardId == CommanderId
                    ? card with { TypeLine = null, ManaCost = null }
                    : card)
                .ToArray());

        Task<AgentCardRulings?> IAgentCardFacts.GetRulingsAsync(Guid canonicalId, CancellationToken cancellationToken) =>
            Task.FromResult<AgentCardRulings?>(null);

        AgentRunRootVolume IAgentRunRootProbe.GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }
}
