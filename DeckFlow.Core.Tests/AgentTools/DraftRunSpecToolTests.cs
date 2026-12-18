using System.Collections;
using System.CommandLine;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Extensions.DependencyInjection;
using RestSharp;

namespace DeckFlow.Core.Tests.AgentTools;

/// <summary>Exercises the draft command with a fake deck loader and offline Scryfall transport.</summary>
public sealed class DraftRunSpecToolTests
{
    private const string Archidekt = "https://archidekt.com/decks/42";
    private const string Moxfield = "https://moxfield.com/decks/example";
    private const string Commander = "Fixture Commander";
    private const string Unknown = "Unknown Card";

    /// <summary>Checks the Archidekt draft's deck, catalog, and board order.</summary>
    [Fact]
    public async Task Draft_ArchidektMaybeboard_WritesDeckCatalogAndBoardInOrder()
    {
        using var fixture = new Fixture(Deck(Entry("Zulu", "maybeboard"), Entry("Alpha", "maybeboard")));
        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        var spec = fixture.Read();
        var commander = Assert.Single(spec.Commanders);
        Assert.Equal(1, commander.Slot);
        Assert.Equal(Commander, spec.CanonicalCards[commander.CardId].Name);
        Assert.Equal(commander.CardId, Assert.Single(spec.InitialDeck, card => card.Zone == AgentZone.CommandZone).CardId);
        Assert.Equal(100, spec.InitialDeck.Sum(card => card.Quantity));
        Assert.Equal(102, spec.CanonicalCards.Count);
        Assert.Equal(fixture.SourceNames.Order(), spec.CanonicalCards.Values.Select(card => card.Name).Order());
        AssertBoard(spec, 0, AgentCandidateBoardKind.Maybeboard, "Zulu", "Alpha");
        Assert.Single(spec.CandidateBoards!);
    }

    /// <summary>Checks Moxfield's board mapping and precedence.</summary>
    [Fact]
    public async Task Draft_MoxfieldBoards_WritesSideboardThenConsidering()
    {
        using var fixture = new Fixture(Deck(Entry("Maybe", "maybeboard"), Entry("Side", "sideboard")));
        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));
        var spec = fixture.Read();
        Assert.Equal(2, spec.CandidateBoards!.Count);
        AssertBoard(spec, 0, AgentCandidateBoardKind.Sideboard, "Side");
        AssertBoard(spec, 1, AgentCandidateBoardKind.Considering, "Maybe");
        Assert.Contains("Sideboard", fixture.Output);
        Assert.Contains("Considering", fixture.Output);
    }

    /// <summary>Checks file and stdin imports use the platform-independent mapping.</summary>
    [Fact]
    public async Task Draft_TextBoards_WritesSideboardThenMaybeboard()
    {
        const string text = "1 Island\n\nPossible Includes\n1 Maybe\n\nSideboard\n1 Side";
        var entries = Deck(Entry("Maybe", "maybeboard"), Entry("Side", "sideboard"));
        using var stdin = new Fixture(entries, text);
        using var file = new Fixture(entries);
        var sourcePath = Path.Combine(file.Root, "source.txt");
        File.WriteAllText(sourcePath, text);

        Assert.Equal(0, await stdin.InvokeAsync("-"));
        Assert.Equal(0, await file.InvokeAsync(sourcePath));
        foreach (var fixture in new[] { stdin, file })
        {
            Assert.Equal(text, fixture.Loader.Source);
            var spec = fixture.Read();
            Assert.Equal(2, spec.CandidateBoards!.Count);
            AssertBoard(spec, 0, AgentCandidateBoardKind.Sideboard, "Side");
            AssertBoard(spec, 1, AgentCandidateBoardKind.Maybeboard, "Maybe");
        }
    }

    /// <summary>Checks the reason reported when an import fallback loses its boards.</summary>
    [Fact]
    public async Task Draft_BoardsUnavailable_OmitsBoardsAndReportsFallback()
    {
        using var fixture = new Fixture(Deck(), boardsUnavailable: true);
        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));
        Assert.Null(fixture.Read().CandidateBoards);
        Assert.Contains("fallback", fixture.Output, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("candidate boards", fixture.Output, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Checks that an unresolved board card is warning-only.</summary>
    [Fact]
    public async Task Draft_UnresolvedBoardCard_WarnsAndOmitsCard()
    {
        using var fixture = new Fixture(Deck(Entry(Unknown, "maybeboard"), Entry("Known", "maybeboard")));
        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        var spec = fixture.Read();
        AssertBoard(spec, 0, AgentCandidateBoardKind.Maybeboard, "Known");
        Assert.DoesNotContain(spec.CanonicalCards.Values, card => card.Name == Unknown);
        Assert.Contains(Unknown, fixture.Warnings);
    }

    /// <summary>Checks unresolved cards in each initial-deck zone prevent writing a draft.</summary>
    /// <param name="zone">The zone containing the unresolved card.</param>
    [Theory]
    [InlineData("mainboard")]
    [InlineData("commander")]
    public async Task Draft_UnresolvedInitialDeckCard_ReportsNameWithoutWritingFile(string zone)
    {
        using var fixture = new Fixture(Deck(Entry(Unknown, zone)));
        Assert.NotEqual(0, await fixture.InvokeAsync(Archidekt));
        Assert.Contains(Unknown, fixture.Output);
        Assert.False(File.Exists(fixture.DraftPath));
    }

    /// <summary>Checks the unchanged draft initializes with the default authorization and pool.</summary>
    [Fact]
    public async Task Draft_Defaults_AgentInitAcceptsUnchangedDraftAndSealsOriginalOnly()
    {
        using var fixture = new Fixture(Deck(Entry("Zulu", "maybeboard"), Entry("Alpha", "maybeboard")));
        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        var draft = File.ReadAllBytes(fixture.DraftPath);
        var spec = fixture.Read();
        Assert.Equal(AgentMode.Analyze, spec.Mode);
        Assert.Equal(AgentProvider.Local, spec.KnowledgeSource);
        Assert.Empty(spec.Providers);
        Assert.Null(spec.PoolMode);
        Assert.Contains("UnsupportedPool", fixture.Output);
        Assert.Contains("NotAuthorized", fixture.Output);

        Assert.Equal(AgentPoolMode.OriginalOnly, await fixture.RunInitAsync(spec));
        Assert.Equal(draft, File.ReadAllBytes(fixture.DraftPath));
    }

    /// <summary>Checks multiple printings merge into one identity and one quantity per zone.</summary>
    [Fact]
    public async Task Draft_MultiplePrintings_MergesQuantitiesAndInitializes()
    {
        var island = Entry("Island", "mainboard", 41, "abc", "1");
        var secondPrinting = island with { Quantity = 58, SetCode = "def" };
        using var fixture = new Fixture([Entry(Commander, "commander"), island, secondPrinting]);
        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        var spec = fixture.Read();
        var canonical = Assert.Single(spec.CanonicalCards, pair => pair.Value.Name == "Island");
        var entry = Assert.Single(spec.InitialDeck, card => card.CardId == canonical.Key);
        Assert.Equal(AgentZone.MainDeck, entry.Zone);
        Assert.Equal(99, entry.Quantity);
        Assert.NotNull(fixture.Initialize(spec).Spec);
    }

    /// <summary>Checks the real collection throttle holds its gate for all three offline requests.</summary>
    [Fact]
    public async Task Draft_160DistinctCards_BatchesThreeRequestsInsideCollectionThrottle()
    {
        var extras = Enumerable.Range(1, 60).Select(index => Entry($"Extra {index}", "maybeboard")).ToArray();
        using var fixture = new Fixture(Deck(extras), checkThrottle: true);
        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        Assert.Equal(new[] { 75, 75, 10 }, fixture.Transport.BatchSizes);
        Assert.Equal(160, fixture.Read().CanonicalCards.Count);
    }

    /// <summary>Checks the draft drops commanders and repeats from an Archidekt board.</summary>
    [Fact]
    public async Task Draft_ArchidektCommanderAndRepeatedCard_RemovesAndReportsBoth()
    {
        using var fixture = new Fixture(Deck(Entry(Commander, "maybeboard"),
            Entry("Repeated", "maybeboard"), Entry("Repeated", "maybeboard")));
        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        var spec = fixture.Read();
        AssertBoard(spec, 0, AgentCandidateBoardKind.Maybeboard, "Repeated");
        Assert.Contains($"Commander omitted from Maybeboard: {Commander}", fixture.Warnings);
        Assert.Contains("Duplicate omitted from Maybeboard: Repeated", fixture.Warnings);
        Assert.NotNull(fixture.Initialize(spec).Spec);
    }

    /// <summary>Checks the shared cap retains Sideboard before Considering and preserves source order.</summary>
    [Fact]
    public async Task Draft_MoxfieldBoardsOverCap_KeepsSideboardAndTrimsConsideringInOrder()
    {
        var considering = Enumerable.Range(1, AgentCostTable.MaxCandidateBoardCards)
            .Select(index => $"Considering {index}").Reverse().ToArray();
        using var fixture = new Fixture(Deck([.. considering.Select(name => Entry(name, "maybeboard")),
            Entry("Side Z", "sideboard"), Entry("Side A", "sideboard")]));
        Assert.Equal(0, await fixture.InvokeAsync(Moxfield));
        var spec = fixture.Read();
        AssertBoard(spec, 0, AgentCandidateBoardKind.Sideboard, "Side Z", "Side A");
        AssertBoard(spec, 1, AgentCandidateBoardKind.Considering, considering[..^2]);
        Assert.Contains("Dropped 2 candidate cards", fixture.Warnings);
        Assert.NotNull(fixture.Initialize(spec).Spec);
    }

    /// <summary>Checks drafting creates only the requested file and grants no permission.</summary>
    [Fact]
    public async Task Draft_DeckSource_WritesOnlyDraftAndGrantsNoProviderPermission()
    {
        using var fixture = new Fixture(Deck());
        Assert.Equal(0, await fixture.InvokeAsync(Archidekt));
        Assert.Empty(fixture.Read().Providers);
        Assert.Equal(fixture.DraftPath, Assert.Single(Directory.EnumerateFileSystemEntries(fixture.Root)));
    }

    private static void AssertBoard(AgentCommandRunSpec spec, int index, AgentCandidateBoardKind kind, params string[] names)
    {
        var board = spec.CandidateBoards![index];
        Assert.Equal(kind, board.Kind);
        Assert.Equal(names, board.CardIds.Select(id => spec.CanonicalCards[id].Name));
    }

    private static DeckEntry[] Deck(params DeckEntry[] extras) =>
        [Entry(Commander, "commander"), .. Enumerable.Range(1, 99).Select(index => Entry($"Deck {index}", "mainboard")), .. extras];

    private static DeckEntry Entry(string name, string board, int quantity = 1, string? set = null, string? collector = null) =>
        new()
        {
            Name = name,
            NormalizedName = CardNormalizer.Normalize(name),
            Board = board,
            Quantity = quantity,
            SetCode = set,
            CollectorNumber = collector
        };

    private sealed class Fixture : IDisposable
    {
        private readonly StringWriter _stdout = new();
        private readonly StringWriter _stderr = new();
        private readonly StringReader _stdin;

        internal Fixture(DeckEntry[] entries, string text = "", bool boardsUnavailable = false, bool checkThrottle = false)
        {
            _stdin = new StringReader(text);
            Loader = new FakeDeckLoader(new DeckSourceLoadResult(entries.ToList(),
                boardsUnavailable ? "Fallback import did not return boards." : null, IncludedBoardsUnavailable: boardsUnavailable));
            Transport = new CollectionTransport(entries, checkThrottle);
        }

        internal string Root { get; } = Directory.CreateTempSubdirectory("draft-run-spec-").FullName;
        internal string DraftPath => Path.Combine(Root, "draft.json");
        internal string Output => _stdout.ToString();
        internal string Warnings
        {
            get
            {
                using var json = JsonDocument.Parse(Output);
                return string.Join("\n", json.RootElement.GetProperty("warnings").EnumerateArray().Select(value => value.GetString()));
            }
        }

        internal IEnumerable<string> SourceNames => Transport.Cards.Select(card => card.Name).Distinct();
        internal FakeDeckLoader Loader { get; }
        internal CollectionTransport Transport { get; }

        internal Task<int> InvokeAsync(string source)
        {
            var root = new RootCommand
            {
                AgentToolCommands.Build(_ => new ServiceCollection()
                    .AddSingleton<IDeckEntryLoader>(Loader)
                    .AddSingleton<IScryfallRestClientFactory>(Transport)
                    .BuildServiceProvider(), (_, _) => Task.CompletedTask, GetEnvironment, _stdout, _stderr, _stdin)
            };
            return AgentToolCommandLine.InvokeAsync(root, ["tool", "draft-run-spec", "--deck", source, "--output", DraftPath]);
        }

        internal AgentCommandRunSpec Read() => AgentCommandJson.Parse<AgentCommandRunSpec>(AgentCommandJson.ReadFile(DraftPath));

        internal AgentRunInitResult Initialize(AgentCommandRunSpec spec) =>
            AgentRunInitializer.Initialize(spec.ToRequest(WriteBudget()), new AgentCommandBudgetFiles(), DateTimeOffset.UtcNow);

        internal async Task<AgentPoolMode> RunInitAsync(AgentCommandRunSpec spec)
        {
            var facts = new FixtureFacts(spec.CanonicalCards);
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            var probe = new RunRootProbe();
            var root = new RootCommand
            {
                AgentCommands.Build(GetEnvironment, stdout, stderr, TextReader.Null, rootProbe: probe,
                    cardResolutionServices: () => new ServiceCollection().AddSingleton<IAgentCommanderFacts>(facts)
                        .AddSingleton<IAgentCardFacts>(facts).BuildServiceProvider())
            };
            var exit = await AgentToolCommandLine.InvokeAsync(root, ["agent", "init", DraftPath, WriteBudget()]);
            Assert.True(exit == 0, stdout.ToString());
            using var json = JsonDocument.Parse(stdout.ToString());
            var runId = json.RootElement.GetProperty("runId").GetString()!;
            var store = new AgentRunStore(Root, probe, TimeProvider.System);
            return store.Open(runId).Value!.RunSpec.Authorization.Pool.Mode;
        }

        private string? GetEnvironment(string name) => name == "MTG_DATA_DIR" ? Root : null;

        private string WriteBudget()
        {
            var path = Path.Combine(Root, "budget.json");
            File.WriteAllText(path, """{"observations":10,"proposals":10,"acceptedRevisions":6,"durationMinutes":20}""");
            return path;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            _stdout.Dispose();
            _stderr.Dispose();
            _stdin.Dispose();
            Transport.Dispose();
            Directory.Delete(Root, recursive: true);
        }
    }

    private sealed class FakeDeckLoader(DeckSourceLoadResult result) : IDeckEntryLoader
    {
        internal string? Source { get; private set; }

        /// <inheritdoc />
        public Task<List<DeckEntry>> LoadAsync(DeckLoadRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public Task<DeckSourceLoadResult> LoadFromSourceAsync(string deckSource,
            UnrecognizedPasteBehavior unrecognizedBehavior = UnrecognizedPasteBehavior.ThrowNotRecognized,
            CancellationToken cancellationToken = default)
        {
            Source = deckSource;
            return Task.FromResult(result);
        }

        /// <inheritdoc />
        public void ValidateCommanderDeckSize(string systemName, IReadOnlyList<DeckEntry> entries, int requiredDeckSize = 100) =>
            throw new NotSupportedException();
    }

    private sealed class CollectionTransport(DeckEntry[] entries, bool checkThrottle)
        : HttpMessageHandler, IScryfallRestClientFactory
    {
        internal IReadOnlyList<ScryfallCard> Cards { get; } = entries.Where(entry => entry.Name != Unknown)
            .DistinctBy(entry => (entry.Name, entry.SetCode, entry.CollectorNumber))
            .Select((entry, index) => new ScryfallCard(entry.Name, null, "Creature", null, null, null, null, null,
                entry.SetCode, null, entry.CollectorNumber, Id: new Guid(index + 1, 0, 0, new byte[8]).ToString())).ToArray();

        internal List<int> BatchSizes { get; } = [];

        /// <inheritdoc />
        public RestClient Create() => new(new RestClientOptions("https://api.scryfall.com")
        {
            ConfigureMessageHandler = _ => this
        });

        /// <inheritdoc />
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (checkThrottle)
            {
                // The existing gate must be held while the HTTP transport runs. No timing assertion is needed.
                var gates = (IDictionary)typeof(ScryfallThrottle).GetField("Gates", BindingFlags.Static | BindingFlags.NonPublic)!
                    .GetValue(null)!;
                var gate = gates[ScryfallEndpoint.Collection];
                Assert.NotNull(gate);
                var semaphore = (SemaphoreSlim)gate.GetType().GetProperty("Semaphore")!.GetValue(gate)!;
                Assert.Equal(0, semaphore.CurrentCount);
            }

            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://api.scryfall.com/cards/collection", request.RequestUri!.AbsoluteUri);
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var identifiers = json.RootElement.GetProperty("identifiers");
            BatchSizes.Add(identifiers.GetArrayLength());
            var cards = identifiers.EnumerateArray().Select(identifier => identifier.TryGetProperty("name", out var name)
                    ? Cards.FirstOrDefault(card => card.Name == name.GetString())
                    : Cards.Single(card => card.SetCode == identifier.GetProperty("set").GetString()
                        && card.CollectorNumber == identifier.GetProperty("collector_number").GetString()))
                .OfType<ScryfallCard>().ToList();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new ScryfallCollectionResponse(cards, null))
            };
        }
    }

    private sealed class FixtureFacts(IReadOnlyDictionary<Guid, AgentCommandRunSpec.CardIdentity> cards)
        : IAgentCommanderFacts, IAgentCardFacts
    {
        /// <inheritdoc />
        public AgentCommanderFacts? GetFacts(Guid cardId) => null;

        /// <inheritdoc />
        public Task<IReadOnlyList<AgentCardFacts>?> ResolveAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AgentCardFacts>?>(ids.Select(id => new AgentCardFacts
            {
                CardId = id,
                Name = cards[id].Name
            }).ToArray());

        /// <inheritdoc />
        public Task<AgentCardRulings?> GetRulingsAsync(Guid canonicalId, CancellationToken cancellationToken) =>
            Task.FromResult<AgentCardRulings?>(null);
    }

    private sealed class RunRootProbe : IAgentRunRootProbe
    {
        /// <inheritdoc />
        public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
    }
}
