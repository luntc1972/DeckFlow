using System.CommandLine;
using System.Net;
using System.Text.Json;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Models;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Extensions.DependencyInjection;
using RestSharp;
using Xunit;

namespace DeckFlow.Core.Tests.AgentTools;

public sealed class GoldfishToolTests
{
    [Fact]
    public async Task DefaultBracketsReturnResultsAndReadableReport()
    {
        using var fixture = new Fixture { ProvideCommanderInFallback = true };
        Assert.Equal(0, await fixture.InvokeAsync());

        using var json = fixture.ReadResult();
        var data = json.RootElement.GetProperty("data");
        Assert.Equal(100, data.GetProperty("solo").GetProperty("games").GetInt32());
        Assert.Equal(new[] { 3, 4, 5 }, data.GetProperty("pods").EnumerateArray()
            .Select(pod => pod.GetProperty("bracket").GetInt32()));
        var packet = json.RootElement.GetProperty("packet").GetString()!;
        JsonElement coverage = data.GetProperty("coverage");
        Assert.Equal(1, coverage.GetProperty("nonlandCopies").GetInt32());
        Assert.Equal(1, coverage.GetProperty("fullCopies").GetInt32());
        Assert.Equal(1d, coverage.GetProperty("share").GetDouble());
        Assert.Empty(coverage.GetProperty("partialCards").EnumerateArray());
        Assert.Empty(coverage.GetProperty("noneCards").EnumerateArray());
        Assert.Contains("Oracle text coverage", packet);
        Assert.Contains("Solo clock", packet);
        Assert.Contains("What beat you", packet);
        Assert.Contains("Cards the simulator could not read", packet);
        Assert.Contains("cEDH-leaning table", packet);
        Assert.Contains("What changes to the deck", packet);
        Assert.Equal(new[] { "Test Commander" }, fixture.FallbackRequests);
    }

    [Fact]
    public async Task OneBracketCanBeSelected()
    {
        using var fixture = new Fixture();
        Assert.Equal(0, await fixture.InvokeAsync("--bracket 4 --seed 17"));

        using var json = fixture.ReadResult();
        var pod = Assert.Single(json.RootElement.GetProperty("data").GetProperty("pods").EnumerateArray());
        Assert.Equal(4, pod.GetProperty("bracket").GetInt32());
        Assert.True(pod.GetProperty("winRateInterval").GetProperty("upper").GetDouble() > 0);
    }

    [Fact]
    public async Task BracketsCanBeRepeated()
    {
        using var fixture = new Fixture();
        Assert.Equal(0, await fixture.InvokeAsync("--bracket 5 --bracket 3"));

        using var json = fixture.ReadResult();
        var brackets = json.RootElement.GetProperty("data").GetProperty("pods").EnumerateArray()
            .Select(pod => pod.GetProperty("bracket").GetInt32());
        Assert.Equal(new[] { 3, 5 }, brackets.Order());
    }

    [Theory]
    [InlineData("--bracket 2", "Goldfish brackets must be between 3 and 5.")]
    [InlineData("--bracket 6", "Goldfish brackets must be between 3 and 5.")]
    [InlineData("--games 99", "Goldfish games must be between 100 and 20,000.")]
    [InlineData("--games 20001", "Goldfish games must be between 100 and 20,000.")]
    public async Task InvalidOptionsReturnInputErrors(string argument, string message)
    {
        using var fixture = new Fixture();
        Assert.Equal(4, await fixture.InvokeAsync(argument, games: null));
        Assert.Contains(message, fixture.Error);
    }

    [Fact]
    public async Task MissingCommanderReturnsInputError()
    {
        using var fixture = new Fixture { OmitCommander = true };
        Assert.NotEqual(0, await fixture.InvokeAsync("--bracket 3"));
        Assert.Contains("needs one or two commanders", fixture.Error);
    }

    [Fact]
    public async Task CommanderOverridePromotesNamedLibraryCard()
    {
        using var fixture = new Fixture { IncludeComboPiece = true };
        Assert.Equal(0, await fixture.InvokeAsync("--bracket 3 --commander \"Combo Piece\""));
        var commander = Assert.Single(fixture.SpellbookEntries, entry => entry.Board == "commander");
        Assert.Equal("Combo Piece", commander.Name);
        Assert.Contains(fixture.SpellbookEntries, entry => entry.Name == "Test Commander" && entry.Board == "mainboard");
    }

    [Fact]
    public async Task UnavailableSpellbookReturnsWarning()
    {
        using var fixture = new Fixture { SpellbookResult = null };
        Assert.Equal(0, await fixture.InvokeAsync("--bracket 3"));

        using var json = fixture.ReadResult();
        Assert.Contains("Combo lookup was unavailable", Warning(json));
    }

    [Fact]
    public async Task CoverageJsonIncludesUnreadLinesAndThePacketWarnsFirst()
    {
        using var fixture = new Fixture { IncludeComboPiece = true };
        Assert.Equal(0, await fixture.InvokeAsync("--bracket 3"));

        using var json = fixture.ReadResult();
        JsonElement coverage = json.RootElement.GetProperty("data").GetProperty("coverage");
        Assert.Equal(0.5, coverage.GetProperty("share").GetDouble());
        JsonElement card = Assert.Single(coverage.GetProperty("noneCards").EnumerateArray());
        Assert.Equal("Combo Piece", card.GetProperty("name").GetString());
        JsonElement line = Assert.Single(card.GetProperty("lines").EnumerateArray());
        Assert.Equal("You get a poison counter.", line.GetProperty("text").GetString());
        Assert.Equal("Unread", line.GetProperty("status").GetString());
        Assert.StartsWith("**Win rates are not reliable for this deck.**",
            json.RootElement.GetProperty("packet").GetString()!);
    }

    [Fact]
    public async Task UnresolvedLibraryCardStillCountsTowardSixtyCards()
    {
        using var fixture = new Fixture { IncludeUnknown = true };
        Assert.Equal(0, await fixture.InvokeAsync("--bracket 3"));

        using var json = fixture.ReadResult();
        Assert.Contains("'Unknown Card'", Warning(json));
        Assert.Contains("Unknown Card", json.RootElement.GetProperty("packet").GetString()!);
        Assert.Equal(new[] { "Unknown Card" }, fixture.FallbackRequests);
    }

    [Fact]
    public async Task UnresolvedCommanderIsNamedBeforeLibrarySizeValidation()
    {
        using var fixture = new Fixture { OmitCommanderFromLookup = true, LibrarySize = 59 };
        Assert.NotEqual(0, await fixture.InvokeAsync("--bracket 3"));
        Assert.Contains("Could not resolve commander 'Test Commander'.", fixture.Error);
    }

    [Fact]
    public async Task OnlyNamedWinningCombosAreIncluded()
    {
        string[] pieces = ["Test Commander", "Combo Piece"];
        using var fixture = new Fixture
        {
            IncludeComboPiece = true,
            SpellbookResult = new CommanderSpellbookResult(
                [
                    new SpellbookCombo(pieces, ["Infinite DAMAGE"], ""),
                    new SpellbookCombo(pieces, ["Win the game"], "")
                    {
                        TemplateRequirements = [new SpellbookTemplateRequirement("Another permanent", 1)],
                    },
                    new SpellbookCombo(pieces, ["Infinite mana"], ""),
                    new SpellbookCombo(pieces, ["You lose the game"], ""),
                    new SpellbookCombo(pieces, ["Infinite self-mill"], ""),
                ], []),
        };
        Assert.Equal(0, await fixture.InvokeAsync("--bracket 3"));

        using var json = fixture.ReadResult();
        var data = json.RootElement.GetProperty("data");
        Assert.Equal(4, data.GetProperty("skippedCombos").GetInt32());
        Assert.True(data.GetProperty("solo").GetProperty("wins").GetProperty("combo").GetInt32() > 0);
    }

    private static string Warning(JsonDocument json) =>
        Assert.Single(json.RootElement.GetProperty("warnings").EnumerateArray()).GetString()!;

    private sealed class Fixture : IDisposable, IDeckEntryLoader, IScryfallCardResolver, ICommanderSpellbookService
    {
        private static readonly ScryfallCard Commander = new(
            "Test Commander", "{0}", "Legendary Creature — Fish", null, "0", "1", [], [], null, null, null);
        private static readonly ScryfallCard Island = new(
            "Island", null, "Basic Land — Island", "({T}: Add {U}.)", null, null, [], ["U"], null, null, null);
        private static readonly ScryfallCard ComboPiece = new(
            "Combo Piece", "{0}", "Sorcery", "You get a poison counter.", null, null, [], [], null, null, null);

        private readonly StringWriter _stdout = new();
        private readonly StringWriter _stderr = new();
        public string Error => _stdout.ToString() + _stderr;
        public bool OmitCommander { get; init; }
        public bool OmitCommanderFromLookup { get; init; }
        public bool ProvideCommanderInFallback { get; init; }
        public bool IncludeUnknown { get; init; }
        public bool IncludeComboPiece { get; init; }
        public int LibrarySize { get; init; } = 60;
        public CommanderSpellbookResult? SpellbookResult { get; init; } = new([], []);
        public List<string> FallbackRequests { get; } = [];
        public IReadOnlyList<DeckEntry> SpellbookEntries { get; private set; } = [];

        public async Task<int> InvokeAsync(string arguments = "", int? games = 100)
        {
            using var stdin = new StringReader("60 Island");
            var root = new RootCommand
            {
                AgentToolCommands.Build(BuildHost, (_, _) => Task.CompletedTask,
                    name => name == "MTG_DATA_DIR" ? Path.GetTempPath() : null, _stdout, _stderr, stdin),
            };
            string gameOption = games is int count ? $"--games {count}" : "";
            return await root.InvokeAsync($"tool goldfish --knowledge-source local --deck - {gameOption} {arguments}");
        }

        public JsonDocument ReadResult() => JsonDocument.Parse(_stdout.ToString());

        private ServiceProvider BuildHost(AgentToolHostOptions options)
        {
            var services = new ServiceCollection();
            services.AddDeckFlowToolServices(options.ContentRoot);
            services.AddSingleton<IDeckEntryLoader>(this);
            services.AddSingleton<IScryfallCardResolver>(this);
            services.AddSingleton<ICommanderSpellbookService>(this);
            return services.BuildServiceProvider();
        }

        public Task<DeckSourceLoadResult> LoadFromSourceAsync(string deckSource,
            UnrecognizedPasteBehavior unrecognizedBehavior = UnrecognizedPasteBehavior.ThrowNotRecognized,
            CancellationToken cancellationToken = default)
        {
            List<DeckEntry> entries =
            [
                Entry("Island", LibrarySize - (IncludeUnknown ? 1 : 0) - (IncludeComboPiece && !OmitCommander ? 1 : 0)),
            ];
            if (!OmitCommander)
            {
                entries.Insert(0, Entry(Commander.Name, 1, "commander"));
            }

            if (IncludeUnknown)
            {
                entries.Add(Entry("Unknown Card", 1));
            }

            if (IncludeComboPiece)
            {
                entries.Add(Entry(ComboPiece.Name, 1));
            }

            return Task.FromResult(new DeckSourceLoadResult(entries, null));
        }

        public Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(
            RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted)
        {
            List<ScryfallCard> cards = [Island];
            if (!OmitCommander && !OmitCommanderFromLookup && !ProvideCommanderInFallback)
            {
                cards.Add(Commander);
            }

            if (IncludeComboPiece)
            {
                cards.Add(ComboPiece);
            }

            return Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
            {
                StatusCode = HttpStatusCode.OK,
                Data = new ScryfallCollectionResponse(cards, null),
            });
        }

        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken)
        {
            FallbackRequests.Add(cardName);
            return Task.FromResult(ProvideCommanderInFallback && cardName == Commander.Name ? Commander : null);
        }

        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<CommanderSpellbookResult?> FindCombosAsync(
            IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken = default)
        {
            SpellbookEntries = entries;
            return Task.FromResult(SpellbookResult);
        }

        public Task<List<DeckEntry>> LoadAsync(DeckLoadRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public void ValidateCommanderDeckSize(string systemName, IReadOnlyList<DeckEntry> entries, int requiredDeckSize = 100) =>
            throw new NotSupportedException();

        public void Dispose()
        {
            _stdout.Dispose();
            _stderr.Dispose();
        }

        private static DeckEntry Entry(string name, int quantity, string board = "mainboard") => new()
        {
            Name = name,
            NormalizedName = name.ToLowerInvariant(),
            Board = board,
            Quantity = quantity,
        };
    }
}
