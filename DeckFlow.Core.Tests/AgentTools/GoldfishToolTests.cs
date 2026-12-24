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
        Assert.Empty(data.GetProperty("skippedCombos").EnumerateArray());
        Assert.True(data.GetProperty("solo").GetProperty("wins").GetProperty("combo").GetInt32() > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InfiniteDeathTriggersWinWithZulaportCutthroat(bool hasPayoff)
    {
        ScryfallCard? payoff = hasPayoff ? new ScryfallCard(
            "Zulaport Cutthroat", "{1}", "Creature — Human Rogue Ally",
            "Whenever Zulaport Cutthroat or another creature you control dies, each opponent loses 1 life and you gain 1 life.",
            "1", "1", [], ["B"], null, null, null) : null;

        await AssertComboResult("Infinite death triggers", payoff,
            hasPayoff ? null : "no payoff in the deck for infinite death triggers");
    }

    [Theory]
    [InlineData("Infinite lifeloss for up to two target opponents")]
    [InlineData("Infinite lifeloss for target opponent")]
    [InlineData("Infinite lifeloss for one opponent")]
    [InlineData("Infinite creature LTB")]
    [InlineData("Infinite self-mill")]
    public async Task UnsupportedResultsAreNamed(string result)
    {
        await AssertComboResult(result, null, "the result is not one the simulator can win with");
    }

    [Theory]
    [InlineData("Infinite {C} mana", "{4}", false, true)]
    [InlineData("Infinite colorless mana", "{2}{U}", false, false)]
    [InlineData("Infinite mana", "{2}{U}", false, false)]
    [InlineData("Near-infinite colored mana", "{2}{U}", false, true)]
    [InlineData("Infinite {U} mana", "{2}{U}", false, true)]
    [InlineData("Infinite colored mana", "{4}", true, false)]
    public async Task InfiniteManaRequiresARepeatableDrawItCanPayFor(string result, string cost, bool taps, bool wins)
    {
        ScryfallCard payoff = cost == "{4}" && !taps ? new ScryfallCard(
            "Thrasios, Triton Hero", "{1}{U}", "Legendary Creature — Merfolk Wizard",
            "{4}: Scry 1, then reveal the top card of your library. If it's a land card, put it onto the battlefield tapped. Otherwise, draw a card.\nPartner",
            "1", "3", [], ["G", "U"], null, null, null)
            : new ScryfallCard("Draw Engine", "{0}", "Artifact",
                taps ? $"{cost}, {{T}}: Draw a card." : $"{cost}: Draw a card.", null, null, [], [], null, null, null);

        await AssertComboResult(result, payoff, wins ? null : $"no payoff in the deck for {result.ToLowerInvariant()}");
    }

    [Fact]
    public async Task SkippedComboPacketNamesOnlyFiveAndJsonKeepsAllReasons()
    {
        using var fixture = new Fixture
        {
            IncludeComboPiece = true,
            SpellbookResult = new CommanderSpellbookResult(
                [
                    new SpellbookCombo(["Test Commander"], ["Win the game"], "")
                    {
                        TemplateRequirements = [new SpellbookTemplateRequirement("Another permanent", 1)],
                    },
                    new SpellbookCombo(["Missing First"], ["Win the game"], ""),
                    new SpellbookCombo(["Missing First", "Combo Piece", "Island", "Fourth", "Fifth"], ["Win the game"], ""),
                    new SpellbookCombo(["Combo Piece"], ["Infinite creature LTB"], ""),
                    new SpellbookCombo(["Test Commander", "Combo Piece"], ["Infinite death triggers"], ""),
                    new SpellbookCombo(["Missing Sixth"], ["Infinite damage"], ""),
                    new SpellbookCombo(["Combo Piece", "Test Commander"], ["Infinite death triggers"], ""),
                ], []),
        };

        Assert.Equal(0, await fixture.InvokeAsync("--bracket 3"));

        using var json = fixture.ReadResult();
        var skipped = json.RootElement.GetProperty("data").GetProperty("skippedCombos");
        Assert.Equal(new[]
        {
            "needs a card that is not named", "a piece is not in the deck", "more than four cards",
            "the result is not one the simulator can win with", "no payoff in the deck for infinite death triggers",
            "a piece is not in the deck",
        }, skipped.EnumerateArray().Select(combo => combo.GetProperty("reason").GetString()));
        string packet = json.RootElement.GetProperty("packet").GetString()!;
        Assert.Contains("Commander Spellbook combos excluded from these games — 6.", packet);
        Assert.Contains("Test Commander, Combo Piece — no payoff in the deck for infinite death triggers.", packet);
        Assert.DoesNotContain("Missing Sixth", packet);
    }

    private static async Task AssertComboResult(string result, ScryfallCard? payoff, string? skippedReason)
    {
        using var fixture = new Fixture
        {
            IncludeComboPiece = true,
            Payoff = payoff,
            SpellbookResult = new CommanderSpellbookResult([new SpellbookCombo(["Combo Piece"], [result], "")], []),
        };

        Assert.Equal(0, await fixture.InvokeAsync("--bracket 3"));

        using var json = fixture.ReadResult();
        var data = json.RootElement.GetProperty("data");
        var skipped = data.GetProperty("skippedCombos");
        int wins = data.GetProperty("solo").GetProperty("wins").GetProperty("combo").GetInt32();
        string packet = json.RootElement.GetProperty("packet").GetString()!;
        Assert.Contains("Drawing the whole deck with unlimited mana counts as a win.", packet);
        if (skippedReason is null)
        {
            Assert.Empty(skipped.EnumerateArray());
            Assert.True(wins > 0);
        }
        else
        {
            var combo = Assert.Single(skipped.EnumerateArray());
            Assert.Equal("Combo Piece", Assert.Single(combo.GetProperty("cardNames").EnumerateArray()).GetString());
            Assert.Equal(skippedReason, combo.GetProperty("reason").GetString());
            Assert.Contains($"Combo Piece — {skippedReason}.", packet);
            Assert.Equal(0, wins);
        }
    }

    private static string Warning(JsonDocument json) =>
        Assert.Single(json.RootElement.GetProperty("warnings").EnumerateArray()).GetString()!;

    private sealed class Fixture : IDisposable, IDeckEntryLoader, IScryfallCardResolver, ICommanderSpellbookService
    {
        private static readonly ScryfallCard Commander = new(
            "Test Commander", "{0}", "Legendary Creature — Fish", null, "0", "1", [], [], null, null, null);
        private static readonly ScryfallCard Island = new(
            "Island", null, "Basic Land — Island", "({T}: Add {U}.)", null, null, [], ["U"], null, null, null, ProducedMana: ["U"]);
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
        public ScryfallCard? Payoff { get; init; }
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
            services.AddSingleton(options);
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
                Entry("Island", LibrarySize - (IncludeUnknown ? 1 : 0) - (IncludeComboPiece && !OmitCommander ? 1 : 0) - (Payoff is null ? 0 : 1)),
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

            if (Payoff is not null)
            {
                entries.Add(Entry(Payoff.Name, 1));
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

            if (Payoff is not null)
            {
                cards.Add(Payoff);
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
