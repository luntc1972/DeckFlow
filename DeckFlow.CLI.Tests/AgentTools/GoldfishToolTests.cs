using System.CommandLine;
using System.Net;
using System.Text.Json;
using DeckFlow.CLI.AgentTools;
using DeckFlow.CLI.AgentTools.Commands;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Models;
using DeckFlow.Web.Extensions;
using DeckFlow.Web.Services.Goldfish;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RestSharp;
using Xunit;

namespace DeckFlow.Core.Tests.AgentTools;

/// <summary>Exercises Goldfish tool requests, reports, combo coverage, and saved card readings.</summary>
public sealed class GoldfishToolTests
{
    /// <summary>Verifies that an ordinary request includes the default brackets and a readable packet.</summary>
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
        Assert.Contains("Solo games already won by the table's clock", packet);
        Assert.Contains("## Rival pace", packet);
        Assert.Contains("Opponent seat odds: bracket 3 (aggro 35%, midrange 35%, combo 15%, control 15%)", packet);
        Assert.Contains("## Results by opponent type", packet);
        Assert.Contains("## If the pod mix is different", packet);
        var health = data.GetProperty("health");
        Assert.Equal(100, health.GetProperty("games").GetInt32());
        Assert.Equal(4, health.GetProperty("wipes").GetArrayLength());
        Assert.Contains("## Deck health", packet, StringComparison.Ordinal);
        Assert.Contains("### After a board wipe", packet, StringComparison.Ordinal);
        Assert.Contains("| No opposition |", packet, StringComparison.Ordinal);
        Assert.False(data.TryGetProperty("pod", out _));
        Assert.False(data.GetProperty("solo").TryGetProperty("archetypes", out _));
        foreach (var pod in data.GetProperty("pods").EnumerateArray().Concat(data.GetProperty("pacePods").EnumerateArray()))
        {
            var archetypes = pod.GetProperty("archetypes");
            Assert.Equal(4, archetypes.GetArrayLength());
            Assert.All(archetypes.EnumerateArray(), opponent =>
            {
                Assert.InRange(opponent.GetProperty("twiceAsCommonWinRate").GetDouble(), 0, 1);
                Assert.InRange(opponent.GetProperty("halfAsCommonWinRate").GetDouble(), 0, 1);
                Assert.True(opponent.GetProperty("winRateInterval").TryGetProperty("lower", out _));
            });
        }
        Assert.All(data.GetProperty("pods").EnumerateArray(),
            pod => Assert.InRange(pod.GetProperty("soloWinRateByPodClock").GetDouble(), 0, 1));
        Assert.Equal(new[] { 2, 2, 2, 4, 4, 4 }, data.GetProperty("pacePods").EnumerateArray()
            .Select(pod => pod.GetProperty("rivalDelay").GetInt32()));
        Assert.Contains("What beat you", packet);
        Assert.Contains("Cards the simulator could not read", packet);
        Assert.Contains("cEDH-leaning table", packet);
        Assert.Contains("What changes to the deck", packet);
        Assert.Equal(new[] { "Test Commander" }, fixture.FallbackRequests);
    }

    /// <summary>Verifies that a request can select a single bracket.</summary>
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

    /// <summary>Checks explicit delay reporting and suppression of pace rows.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(8)]
    public async Task ExplicitRivalDelayRunsOnePace(int delay)
    {
        using var fixture = new Fixture();
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket 4 --seed 17 --rival-delay {delay}"));

        using var json = fixture.ReadResult();
        var data = json.RootElement.GetProperty("data");
        Assert.Single(data.GetProperty("pods").EnumerateArray());
        Assert.False(data.TryGetProperty("pacePods", out _));
        string packet = json.RootElement.GetProperty("packet").GetString()!;
        Assert.DoesNotContain("## Rival pace", packet);
        if (delay == 0)
        {
            Assert.False(data.TryGetProperty("rivalDelay", out _));
        }
        else
        {
            Assert.Equal(delay, data.GetProperty("rivalDelay").GetInt32());
            Assert.Contains($"Rival win attempts delayed by {delay}", packet);
        }
    }

    /// <summary>Verifies that repeated bracket options are accepted.</summary>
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

    /// <summary>Verifies that invalid tool options return input errors.</summary>
    [Theory]
    [InlineData("--pod aggro,combo", "--pod requires three of: aggro, midrange, combo, control.")]
    [InlineData("--pod aggro,combo,stax", "--pod requires three of: aggro, midrange, combo, control.")]
    [InlineData("--pod aggro,combo,0", "--pod requires three of: aggro, midrange, combo, control.")]
    [InlineData("--bracket 2", "Goldfish brackets must be between 3 and 5.")]
    [InlineData("--bracket 6", "Goldfish brackets must be between 3 and 5.")]
    [InlineData("--rival-delay -1", "Goldfish rival delay must be between 0 and 8.")]
    [InlineData("--rival-delay 9", "Goldfish rival delay must be between 0 and 8.")]
    [InlineData("--games 99", "Goldfish games must be between 100 and 20,000.")]
    [InlineData("--games 20001", "Goldfish games must be between 100 and 20,000.")]
    public async Task InvalidOptionsReturnInputErrors(string argument, string message)
    {
        using var fixture = new Fixture();
        Assert.Equal(4, await fixture.InvokeAsync(argument, games: null));
        Assert.Contains(message, fixture.Error);
    }

    /// <summary>Checks the learned section is added only when requested, including for a named pod.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("--pod aggro,combo,control")]
    public async Task LearnedPlayIsOptInAndAcceptsNamedPods(string pod)
    {
        using var fixture = new Fixture
        {
            ProvideCommanderInFallback = true,
            LearnSettings = new(12, 24, 24, 12, 12) { Workers = 1 },
        };
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket 3 {pod}"));
        using var baseline = fixture.ReadResult();
        var before = baseline.RootElement.GetProperty("data");
        Assert.False(before.TryGetProperty("learnedPlay", out _));

        Assert.Equal(0, await fixture.InvokeAsync($"--bracket 3 {pod} --learn"));
        using var learned = fixture.ReadResult();
        var after = learned.RootElement.GetProperty("data");
        var report = Assert.Single(after.GetProperty("learnedPlay").EnumerateArray());
        Assert.Equal(3, report.GetProperty("bracket").GetInt32());
        Assert.Equal(12, report.GetProperty("comparison").GetProperty("games").GetInt32());
        Assert.Equal(12, report.GetProperty("soloComparison").GetProperty("games").GetInt32());
        Assert.Equal(0, report.GetProperty("roundsKept").GetInt32());
        Assert.False(report.TryGetProperty("helpfulCards", out _));
        Assert.False(report.TryGetProperty("frequentChanges", out _));
        Assert.Contains("## Learned play", learned.RootElement.GetProperty("packet").GetString());
        foreach (var property in before.EnumerateObject())
        {
            Assert.Equal(property.Value.GetRawText(), after.GetProperty(property.Name).GetRawText());
        }
    }

    /// <summary>Checks that incompatible modes reject learned play before loading decks.</summary>
    [Theory]
    [InlineData("--deck -", "--learn --ai-brief", "--learn cannot be used with --ai-brief.")]
    [InlineData("--deck a --deck b --deck c --deck d", "--learn", "--learn applies to one-deck mode only.")]
    public async Task LearnedPlayRejectsIncompatibleModes(string decks, string options, string message)
    {
        using var fixture = new Fixture();
        Assert.Equal(4, await fixture.InvokeAsync(options, deckArguments: decks));
        Assert.Contains(message, fixture.Error);
        Assert.Empty(fixture.LoadedSources);
    }

    /// <summary>Verifies that a named pod appears in JSON without generic mixed-pod estimates.</summary>
    [Theory]
    [InlineData("aggro,combo,control")]
    [InlineData("  AgGrO , COMBO, control  ")]
    public async Task NamedPodAppearsInJsonAndOmitsMixEstimates(string pod)
    {
        using var fixture = new Fixture { ProvideCommanderInFallback = true };
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket 3 --rival-delay 0 --pod \"{pod}\""));

        using var json = fixture.ReadResult();
        var data = json.RootElement.GetProperty("data");
        Assert.Equal(new[] { "Aggro", "Combo", "Control" },
            data.GetProperty("pod").EnumerateArray().Select(entry => entry.GetString()!));
        var opponents = Assert.Single(data.GetProperty("pods").EnumerateArray()).GetProperty("archetypes");
        Assert.Equal(3, opponents.GetArrayLength());
        Assert.All(opponents.EnumerateArray(), opponent =>
        {
            Assert.False(opponent.TryGetProperty("twiceAsCommonWinRate", out _));
            Assert.False(opponent.TryGetProperty("halfAsCommonWinRate", out _));
        });
        var packet = json.RootElement.GetProperty("packet").GetString()!;
        Assert.Contains("Named pod: aggro, combo, control.", packet);
        Assert.Contains("## Results by opponent type", packet);
        Assert.DoesNotContain("## If the pod mix is different", packet);
    }

    private const string TableDecks = "--deck https://example.test/fourth --deck https://example.test/second --deck https://example.test/third";
    private const string SameDeck = "--deck https://example.test/shared";

    /// <summary>Only one or four deck arguments are accepted.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public async Task InvalidDeckCountNamesDeckOption(int count)
    {
        using var fixture = new Fixture();
        string deckArgs = string.Join(" ", Enumerable.Repeat(SameDeck, count));
        Assert.Equal(AgentToolExitCodes.ToolError, await fixture.InvokeAsync(deckArguments: deckArgs));
        Assert.Contains("--deck requires one or four decks.", fixture.Error);
    }

    /// <summary>Four decks reject one-deck controls, invalid game counts, and multiple stdin reads.</summary>
    [Theory]
    [InlineData(TableDecks + " --bracket 3", "--bracket applies to one-deck mode only.")]
    [InlineData(TableDecks + " --commander Island", "--commander applies to one-deck mode only.")]
    [InlineData(TableDecks + " --rival-delay 0", "--rival-delay applies to one-deck mode only.")]
    [InlineData(TableDecks + " --pod aggro,combo,control", "--pod applies to one-deck mode only.")]
    [InlineData(TableDecks + " --games 99", "--games must be between 100 and 20,000.")]
    [InlineData(TableDecks + " --games 20001", "--games must be between 100 and 20,000.")]
    [InlineData("--threats", "--threats applies to four-deck mode only.")]
    [InlineData(TableDecks + " --threats --ai-brief", "--threats cannot be used with --ai-brief.")]
    [InlineData(TableDecks + " --ai-brief --no-ai-cards", "are mutually exclusive.")]
    [InlineData(TableDecks + " --ai-brief --ai-cards readings.json", "are mutually exclusive.")]
    [InlineData(TableDecks + " --no-ai-cards --ai-cards readings.json", "are mutually exclusive.")]
    [InlineData("--deck - " + SameDeck + " " + SameDeck, "--deck accepts at most one deck from stdin.")]
    public async Task InvalidTableOptionsNameTheOption(string arguments, string message)
    {
        using var fixture = new Fixture();
        Assert.Equal(AgentToolExitCodes.ToolError, await fixture.InvokeAsync(arguments, games: null));
        Assert.Contains(message, fixture.Error);
    }

    /// <summary>Stdin and URL decks are prepared in argument order and delivered to the table in that order.</summary>
    [Fact]
    public async Task TablePreservesDeckOrderAndSeed()
    {
        using var fixture = new Fixture { NameCommandersBySource = true };
        Assert.Equal(0, await fixture.InvokeAsync(TableDecks + " --seed 83"));
        using var json = fixture.ReadResult();
        var data = json.RootElement.GetProperty("data");
        Assert.Equal(83, data.GetProperty("seed").GetInt32());
        Assert.False(data.TryGetProperty("threats", out _));
        Assert.False(data.TryGetProperty("health", out _));
        string? packet = json.RootElement.GetProperty("packet").GetString();
        Assert.DoesNotContain("## Deck health", packet, StringComparison.Ordinal);
        Assert.Contains("Plan cards", packet);
        Assert.Contains("Playable answers", packet);
        Assert.Equal(100, data.GetProperty("games").GetInt32());
        Assert.Equal(new[] { "60 Island", "https://example.test/fourth", "https://example.test/second", "https://example.test/third" },
            fixture.LoadedSources);
        Assert.Collection(data.GetProperty("seats").EnumerateArray(),
            seat => AssertSeat(seat, 1, "Test Commander"),
            seat => AssertSeat(seat, 2, "Commander fourth"),
            seat => AssertSeat(seat, 3, "Commander second"),
            seat => AssertSeat(seat, 4, "Commander third"));

        // Check the expected deck and report fields for one named seat.
        static void AssertSeat(JsonElement seat, int position, string name)
        {
            Assert.Equal(position, seat.GetProperty("position").GetInt32());
            Assert.Equal(name, seat.GetProperty("name").GetString());
            var explanation = seat.GetProperty("explanation");
            Assert.Equal(JsonValueKind.Array, explanation.GetProperty("finishCards").ValueKind);
            Assert.Equal(JsonValueKind.Array, explanation.GetProperty("comboLines").ValueKind);
            Assert.Equal(JsonValueKind.Array, explanation.GetProperty("interactionCards").ValueKind);
        }
    }

    /// <summary>The same deck may occupy all four positions.</summary>
    [Fact]
    public async Task TableAllowsTheSameListFourTimes()
    {
        using var fixture = new Fixture();
        string deckArgs = string.Join(" ", Enumerable.Repeat(SameDeck, 4));
        Assert.Equal(0, await fixture.InvokeAsync(deckArguments: deckArgs));
        using var json = fixture.ReadResult();
        Assert.Equal(4, json.RootElement.GetProperty("data").GetProperty("seats").GetArrayLength());
        Assert.All(fixture.LoadedSources, source => Assert.Equal("https://example.test/shared", source));
    }

    /// <summary>Deck argument, loading and commander failures identify the failing position.</summary>
    [Theory]
    [InlineData("missing-table-deck-list.txt", null, "existing file")]
    [InlineData("https://example.test/bad", "load", "Deck list unavailable.")]
    [InlineData("https://example.test/bad", "commander", "Mark the commander in the deck list.")]
    public async Task TableNamesTheFailingThirdDeck(string argument, string? failure, string message)
    {
        using var fixture = new Fixture { TableFailure = failure };
        Assert.Equal(AgentToolExitCodes.ToolError, await fixture.InvokeAsync($"{SameDeck} --deck {argument} {SameDeck}"));
        Assert.Contains("third deck", fixture.Error);
        Assert.Contains(message, fixture.Error);
    }

    /// <summary>The table brief collects unread cards from all four positions without repeating a shared card.</summary>
    [Fact]
    public async Task TableBriefListsSharedUnreadCardOnce()
    {
        using var fixture = new Fixture { IncludeComboPiece = true, PrepareOnly = true };
        Assert.Equal(0, await fixture.InvokeAsync(TableDecks + " --ai-brief"));
        using var json = fixture.ReadResult();
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("data").ValueKind);
        string packet = json.RootElement.GetProperty("packet").GetString()!;
        Assert.Single(packet.Split('\n'), line => line.TrimEnd('\r') == "Combo Piece");
        Assert.Equal(4, fixture.LoadedSources.Count);
    }

    /// <summary>The table uses imported and saved readings and can ignore them for all seats.</summary>
    [Fact]
    public async Task TableImportsReusesAndIgnoresReadings()
    {
        using var fixture = new Fixture { IncludeComboPiece = true };
        string path = Path.Combine(fixture.DataDirectory, "import.json");
        await File.WriteAllTextAsync(path, DrawReading);
        Assert.Equal(0, await fixture.InvokeAsync(TableDecks + $" --ai-cards \"{path}\""));
        using var imported = fixture.ReadResult();
        Assert.All(imported.RootElement.GetProperty("data").GetProperty("seats").EnumerateArray(),
            seat => Assert.DoesNotContain(seat.GetProperty("unmodelledCards").EnumerateArray(), card => card.GetString() == "Combo Piece"));
        Assert.True(File.Exists(fixture.SavedPath));
        Assert.Equal(0, await fixture.InvokeAsync(TableDecks));
        using var reused = fixture.ReadResult();
        Assert.Equal(imported.RootElement.GetProperty("data").GetRawText(), reused.RootElement.GetProperty("data").GetRawText());

        Assert.Equal(0, await fixture.InvokeAsync(TableDecks + " --no-ai-cards"));
        using var ignored = fixture.ReadResult();
        Assert.All(ignored.RootElement.GetProperty("data").GetProperty("seats").EnumerateArray(),
            seat => Assert.Contains(seat.GetProperty("unmodelledCards").EnumerateArray(), card => card.GetString() == "Combo Piece"));
    }

    /// <summary>Verifies that the tool reports a missing commander as invalid input.</summary>
    [Fact]
    public async Task MissingCommanderReturnsInputError()
    {
        using var fixture = new Fixture { OmitCommander = true };
        Assert.NotEqual(0, await fixture.InvokeAsync("--bracket 3"));
        Assert.Contains("needs one or two commanders", fixture.Error);
    }

    /// <summary>Verifies that the combo lookup retains the supplied deck order and name spellings.</summary>
    [Fact]
    public async Task PodComboLookupPreservesDeckSpellingAndOrder()
    {
        using var fixture = new Fixture { IslandDeckName = "island", IncludeComboPiece = true };

        await fixture.RunServiceAsync();

        Assert.Equal(new[] { "Test Commander", "island", "Combo Piece" },
            fixture.SpellbookEntries.Select(entry => entry.Name));
    }

    /// <summary>Verifies that an explicit commander override moves the named library card into the command zone.</summary>
    [Fact]
    public async Task CommanderOverridePromotesNamedLibraryCard()
    {
        using var fixture = new Fixture { IncludeComboPiece = true };
        Assert.Equal(0, await fixture.InvokeAsync("--bracket 3 --commander \"Combo Piece\""));
        var commander = Assert.Single(fixture.SpellbookEntries, entry => entry.Board == "commander");
        Assert.Equal("Combo Piece", commander.Name);
        Assert.Contains(fixture.SpellbookEntries, entry => entry.Name == "Test Commander" && entry.Board == "mainboard");
    }

    /// <summary>Verifies that a failed Spellbook lookup is visible as a tool warning.</summary>
    [Fact]
    public async Task UnavailableSpellbookReturnsWarning()
    {
        using var fixture = new Fixture { SpellbookResult = null };
        Assert.Equal(0, await fixture.InvokeAsync("--bracket 3"));

        using var json = fixture.ReadResult();
        Assert.Contains("Combo lookup was unavailable", Warning(json));
    }

    /// <summary>Verifies that unread lines are included in coverage JSON and announced early in the packet.</summary>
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

    /// <summary>Verifies that an unresolved library card retains its slot in the sixty-card count.</summary>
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

    /// <summary>Verifies that commander resolution errors identify the card before reporting library size.</summary>
    [Fact]
    public async Task UnresolvedCommanderIsNamedBeforeLibrarySizeValidation()
    {
        using var fixture = new Fixture { OmitCommanderFromLookup = true, LibrarySize = 59 };
        Assert.NotEqual(0, await fixture.InvokeAsync("--bracket 3"));
        Assert.Contains("Could not resolve commander 'Test Commander'.", fixture.Error);
    }

    /// <summary>Verifies that the simulation retains the eligible named winning combos.</summary>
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

    /// <summary>Verifies that a matching death-trigger loop can win through Zulaport Cutthroat.</summary>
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

    /// <summary>Verifies that unsupported combo results appear in the skipped-combo evidence.</summary>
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

    /// <summary>Verifies that infinite mana needs an eligible repeatable draw outlet.</summary>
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

    /// <summary>Verifies that the packet bounds its skipped examples while JSON preserves every reason.</summary>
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

    /// <summary>Checks the expected inclusion or omission of a fixture combo result.</summary>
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

    private const string DrawReading = """
        [{"card":"Combo Piece","line":"You get a poison counter.","outcome":"effects",
          "effects":[{"kind":"draw","trigger":"resolution","amount":1}]}]
        """;

    private const string NoReadingInForce = """
        [{"card":"Combo Piece","line":"You get a poison counter.","outcome":"cannot be expressed"}]
        """;

    /// <summary>Verifies that imported readings persist, reload, and use a common seed in comparisons.</summary>
    [Fact]
    public async Task ImportedReadingsAreSavedReusedAndComparedAtTheSameSeed()
    {
        using var fixture = new Fixture { IncludeComboPiece = true };
        string path = Path.Combine(fixture.DataDirectory, "import.json");
        await File.WriteAllTextAsync(path, DrawReading);

        Assert.Equal(0, await fixture.InvokeAsync("--bracket 3 --seed 100 --no-ai-cards"));
        using var baseline = fixture.ReadResult();
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket 3 --seed 100 --ai-cards \"{path}\""));
        using var imported = fixture.ReadResult();
        Assert.True(File.Exists(fixture.SavedPath));
        File.Delete(path);
        Assert.Equal(0, await fixture.InvokeAsync("--bracket 3 --seed 100"));
        using var reused = fixture.ReadResult();
        Assert.Equal(imported.RootElement.GetRawText(), reused.RootElement.GetRawText());

        var data = imported.RootElement.GetProperty("data");
        var baseData = baseline.RootElement.GetProperty("data");
        Assert.Equal(0, await fixture.InvokeAsync("--bracket 3 --seed 100 --rival-delay 2"));
        using var delayed = fixture.ReadResult();
        var explicitPod = Assert.Single(delayed.RootElement.GetProperty("data").GetProperty("pods").EnumerateArray());
        var pacePod = data.GetProperty("pacePods").EnumerateArray().First();
        Assert.Equal(explicitPod.GetProperty("winRate").GetDouble(), pacePod.GetProperty("winRate").GetDouble());
        Assert.False(pacePod.TryGetProperty("winRateWithoutReadings", out _));
        Assert.Equal(baseData.GetProperty("solo").GetProperty("winRate").GetDouble(),
            data.GetProperty("solo").GetProperty("winRateWithoutReadings").GetDouble());
        Assert.Equal(Assert.Single(baseData.GetProperty("pods").EnumerateArray()).GetProperty("winRate").GetDouble(),
            Assert.Single(data.GetProperty("pods").EnumerateArray()).GetProperty("winRateWithoutReadings").GetDouble());
        Assert.Equal("Combo Piece", Assert.Single(data.GetProperty("aiReadCards").EnumerateArray()).GetString());
        Assert.Equal(1, data.GetProperty("codeReadFullCopies").GetInt32());
        Assert.Equal(2, data.GetProperty("coverage").GetProperty("fullCopies").GetInt32());
        string description = Assert.Single(data.GetProperty("appliedReadings").EnumerateArray()).GetString()!;
        Assert.StartsWith("Combo Piece: ", description);
        string packet = imported.RootElement.GetProperty("packet").GetString()!;
        Assert.Contains("Win rate without AI readings", packet);
        Assert.Contains("AI-read cards — Combo Piece", packet);
        Assert.Contains(description, packet);

        Assert.Equal(0, await fixture.InvokeAsync("--bracket 3 --seed 100 --no-ai-cards"));
        using var ignored = fixture.ReadResult();
        Assert.Equal(baseline.RootElement.GetRawText(), ignored.RootElement.GetRawText());
    }

    /// <summary>Verifies that an inactive reading path preserves the existing packet and JSON bytes.</summary>
    [Fact]
    public async Task NoReadingInForceKeepsMarkdownAndJsonByteIdentical()
    {
        using var fixture = new Fixture { IncludeComboPiece = true };
        Assert.Equal(0, await fixture.InvokeAsync("--bracket 3"));
        using var baseline = fixture.ReadResult();

        string path = Path.Combine(fixture.DataDirectory, "import.json");
        await File.WriteAllTextAsync(path, NoReadingInForce);
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket 3 --ai-cards \"{path}\""));
        using var imported = fixture.ReadResult();
        Assert.True(File.Exists(fixture.SavedPath));
        Assert.Equal(baseline.RootElement.GetProperty("packet").GetString(), imported.RootElement.GetProperty("packet").GetString());
        Assert.Equal(baseline.RootElement.GetProperty("data").GetRawText(), imported.RootElement.GetProperty("data").GetRawText());
        var data = imported.RootElement.GetProperty("data");
        Assert.False(data.TryGetProperty("appliedReadings", out _));
        Assert.False(data.GetProperty("solo").TryGetProperty("winRateWithoutReadings", out _));
    }

    /// <summary>Verifies that invalid imported readings abort before any saved file is written.</summary>
    [Theory]
    [InlineData("malformed")]
    [InlineData("oversized")]
    [InlineData("null")]
    [InlineData("duplicate")]
    public async Task InvalidImportsStopTheRunAndSaveNothing(string kind)
    {
        using var fixture = new Fixture { IncludeComboPiece = true, PrepareOnly = true };
        string path = Path.Combine(fixture.DataDirectory, "import.json");
        string contents = kind switch
        {
            "oversized" => new string(' ', GoldfishReadingReader.MaxCharacters + 1),
            "null" => "[null]",
            "duplicate" => "[" + DrawReading[1..^1] + "," + DrawReading[1..^1] + "]",
            _ => "[{",
        };
        await File.WriteAllTextAsync(path, contents);
        Assert.Equal(AgentToolExitCodes.ToolError, await fixture.InvokeAsync($"--ai-cards \"{path}\""));
        using var json = fixture.ReadResult();
        Assert.Equal("input", json.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Contains("Invalid AI card readings", fixture.Error);
        Assert.False(File.Exists(fixture.SavedPath));
    }

    /// <summary>Verifies that a malformed saved file is ignored without rewriting it.</summary>
    [Theory]
    [InlineData("malformed")]
    [InlineData("oversized")]
    [InlineData("null")]
    [InlineData("duplicate")]
    public async Task InvalidSavedFileIsIgnoredAndPreservedByteForByte(string kind)
    {
        using var fixture = new Fixture { IncludeComboPiece = true };
        string entry = $$"""{"oracleHash":"{{new string('A', 64)}}","reading":{{DrawReading[1..^1]}}}""";
        string contents = kind switch
        {
            "oversized" => new string(' ', GoldfishReadingReader.MaxCharacters + 1),
            "null" => $$"""[{"oracleHash":"{{new string('A', 64)}}","reading":null}]""",
            "duplicate" => $"[{entry},{entry}]",
            _ => "[{",
        };
        await File.WriteAllTextAsync(fixture.SavedPath, contents);
        byte[] original = await File.ReadAllBytesAsync(fixture.SavedPath);

        Assert.Equal(0, await fixture.InvokeAsync("--bracket 3"));
        using var ignored = fixture.ReadResult();
        Assert.Contains("Saved AI card readings were ignored", Warning(ignored));
        Assert.False(ignored.RootElement.GetProperty("data").TryGetProperty("appliedReadings", out _));

        string path = Path.Combine(fixture.DataDirectory, "import.json");
        await File.WriteAllTextAsync(path, DrawReading);
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket 3 --ai-cards \"{path}\""));
        using var imported = fixture.ReadResult();
        Assert.Contains("New AI card readings were not saved.", fixture.Error);
        Assert.True(imported.RootElement.GetProperty("data").TryGetProperty("appliedReadings", out _));
        Assert.Equal(original, await File.ReadAllBytesAsync(fixture.SavedPath));
    }

    /// <summary>Verifies that saved readings become stale when the card's Oracle text changes.</summary>
    [Fact]
    public async Task ChangedOracleTextMakesSavedReadingStaleEvenWhenItsLineStillMatches()
    {
        using var first = new Fixture { IncludeComboPiece = true };
        string path = Path.Combine(first.DataDirectory, "import.json");
        await File.WriteAllTextAsync(path, DrawReading);
        Assert.Equal(0, await first.InvokeAsync($"--bracket 3 --ai-cards \"{path}\""));

        using var changed = new Fixture { IncludeComboPiece = true, ComboOracleText = "You get a poison counter.\nMark the next signal." };
        File.Copy(first.SavedPath, changed.SavedPath);
        Assert.Equal(0, await changed.InvokeAsync("--bracket 3"));
        using var stale = changed.ReadResult();
        Assert.Contains("saved AI card reading is stale", Warning(stale));
        Assert.False(stale.RootElement.GetProperty("data").TryGetProperty("appliedReadings", out _));
        Assert.Equal(await File.ReadAllBytesAsync(first.SavedPath), await File.ReadAllBytesAsync(changed.SavedPath));

        Assert.Equal(0, await changed.InvokeAsync($"--bracket 3 --ai-cards \"{path}\""));
        using var replaced = changed.ReadResult();
        Assert.Contains("saved AI card reading is stale", Warning(replaced));
        Assert.Single(replaced.RootElement.GetProperty("data").GetProperty("appliedReadings").EnumerateArray());
        Assert.Equal(0, await changed.InvokeAsync("--bracket 3"));
        using var reused = changed.ReadResult();
        Assert.Empty(reused.RootElement.GetProperty("warnings").EnumerateArray());
        Assert.Single(reused.RootElement.GetProperty("data").GetProperty("appliedReadings").EnumerateArray());
    }

    /// <summary>Verifies that an unmatched imported Oracle line warns and is excluded from saved readings.</summary>
    [Fact]
    public async Task ImportedReadingWithAnObsoleteLineWarnsAndIsNotSaved()
    {
        using var fixture = new Fixture { IncludeComboPiece = true, ComboOracleText = "Mark the next signal." };
        string path = Path.Combine(fixture.DataDirectory, "import.json");
        await File.WriteAllTextAsync(path, DrawReading);
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket 3 --ai-cards \"{path}\""));
        using var json = fixture.ReadResult();
        Assert.Contains("Found 0", Warning(json));
        Assert.False(json.RootElement.GetProperty("data").TryGetProperty("appliedReadings", out _));
        Assert.False(File.Exists(fixture.SavedPath));
    }

    /// <summary>Reports a refused import's simulation note warning once in either command mode.</summary>
    [Theory]
    [InlineData("")]
    [InlineData(TableDecks)]
    public async Task ImportedReadingForAPlayedLineIsRefusedOnce(string tableDecks)
    {
        const string name = "Mystic Sanctuary";
        const string line = "You get a poison counter.";
        using var fixture = new Fixture
        {
            Payoff = new ScryfallCard(name, null, "Land", line, null, null, [], [], null, null, null),
        };
        string reading = $$"""
            [{"card":"{{name}}","line":"{{line}}","outcome":"effects",
              "effects":[{"kind":"draw","trigger":"landfall","amount":1}]}]
            """;
        string path = Path.Combine(fixture.DataDirectory, "import.json");
        await File.WriteAllTextAsync(path, reading);
        Assert.Equal(0, await fixture.InvokeAsync($"{tableDecks} --ai-cards \"{path}\""));
        using var json = fixture.ReadResult();
        Assert.Contains($"{name}: reading for \"{line}\" was refused because the simulator already plays it: \"Recovers an instant or sorcery on untapped entry.\"", Warning(json));
        Assert.False(json.RootElement.GetProperty("data").TryGetProperty("appliedReadings", out _));
        Assert.False(File.Exists(fixture.SavedPath));
    }

    /// <summary>Uses the run mode to list and import a reading for an opponent spell trigger.</summary>
    [Theory]
    [InlineData("", true)]
    [InlineData(TableDecks, false)]
    public async Task TableOnlyLineAppearsInBriefAndAcceptsImportOnlyForOneDeck(string tableDecks, bool acceptsReading)
    {
        const string name = "Rhystic Study";
        const string line = "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}.";
        using var fixture = new Fixture
        {
            Payoff = new ScryfallCard(name, "{2}{U}", "Enchantment", line, null, null, [], [], null, null, null),
        };
        Assert.Equal(0, await fixture.InvokeAsync($"{tableDecks} --ai-brief"));
        using var brief = fixture.ReadResult();
        string packet = brief.RootElement.GetProperty("packet").GetString()!;
        Assert.Equal(acceptsReading, packet.Contains(line, StringComparison.Ordinal));

        string reading = $$"""
            [{"card":"{{name}}","line":"{{line}}","outcome":"approximate","reason":"Approximates one draw per rival spell.",
              "effects":[{"kind":"draw","trigger":"opponentCastsSpell","amount":1}]}]
            """;
        string path = Path.Combine(fixture.DataDirectory, "import.json");
        await File.WriteAllTextAsync(path, reading);
        Assert.Equal(0, await fixture.InvokeAsync($"{tableDecks} --ai-cards \"{path}\""));
        using var json = fixture.ReadResult();
        Assert.Equal(acceptsReading, json.RootElement.GetProperty("data").TryGetProperty("appliedReadings", out _));
        Assert.Equal(acceptsReading, File.Exists(fixture.SavedPath));
        if (!acceptsReading)
        {
            Assert.Contains($"{name}: reading for \"{line}\" was refused because the simulator already plays it", Warning(json));
        }
    }

    /// <summary>Refuses a saved solo reading when the table already plays its Oracle line.</summary>
    [Fact]
    public async Task TableRefusesSavedReadingForAnAlreadyPlayedLine()
    {
        const string name = "Rhystic Study";
        const string line = "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}.";
        using var fixture = new Fixture
        {
            Payoff = new ScryfallCard(name, "{2}{U}", "Enchantment", line, null, null, [], [], null, null, null),
        };
        string reading = $$"""
            [{"card":"{{name}}","line":"{{line}}","outcome":"approximate","reason":"Approximates one draw per rival spell.",
              "effects":[{"kind":"draw","trigger":"opponentCastsSpell","amount":1}]}]
            """;
        string path = Path.Combine(fixture.DataDirectory, "import.json");
        await File.WriteAllTextAsync(path, reading);
        Assert.Equal(0, await fixture.InvokeAsync($"--ai-cards \"{path}\""));
        Assert.True(File.Exists(fixture.SavedPath));

        const string tableArguments = TableDecks + " --seed 83";
        Assert.Equal(0, await fixture.InvokeAsync(tableArguments));
        using var reused = fixture.ReadResult();
        Assert.Contains($"{name}: reading for \"{line}\" was refused because the simulator already plays it", Warning(reused));

        Assert.Equal(0, await fixture.InvokeAsync(tableArguments + " --no-ai-cards"));
        using var ignored = fixture.ReadResult();
        Assert.Equal(ignored.RootElement.GetProperty("data").GetRawText(), reused.RootElement.GetProperty("data").GetRawText());
    }

    /// <summary>Verifies that incompatible reading options are rejected together.</summary>
    [Theory]
    [InlineData("--ai-brief --no-ai-cards")]
    [InlineData("--ai-brief --ai-cards unused.json")]
    [InlineData("--no-ai-cards --ai-cards unused.json")]
    public async Task ReadingOptionsAreMutuallyExclusive(string arguments)
    {
        using var fixture = new Fixture { PrepareOnly = true };
        Assert.Equal(AgentToolExitCodes.ToolError, await fixture.InvokeAsync(arguments));
        using var json = fixture.ReadResult();
        Assert.Equal("input", json.RootElement.GetProperty("error").GetProperty("code").GetString());
        Assert.Contains("mutually exclusive", fixture.Error);
    }

    /// <summary>Verifies that a reading brief prepares data and labels its keyword lookups without running a simulation.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BriefUsesOnlyPreparationAndLabelsKeywordLookups(bool allFail)
    {
        const string line = "Mark the signals for flying, prowess, kicker, flash, and proliferate.";
        using var fixture = new Fixture
        {
            IncludeComboPiece = true,
            ComboOracleText = line,
            PrepareOnly = true,
            Lookup = allFail ? null : name => name switch
            {
                "Flying" => Rule(name, "702.9", "Exact rules section"),
                "Prowess" => Rule(name, "702.108", "Glossary entry"),
                "Kicker" => Rule(name, "702.33", "Referenced in rule text"),
                "Flash" => Rule(name, "0.0", "Exact rules section"),
                _ => throw new InvalidOperationException("Invented lookup failure."),
            },
        };
        Assert.Equal(0, await fixture.InvokeAsync("--ai-brief"));
        using var json = fixture.ReadResult();
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("data").ValueKind);
        string packet = json.RootElement.GetProperty("packet").GetString()!;
        Assert.Contains(line, packet);
        Assert.Contains("JSON schema", packet);
        Assert.Contains("Spacecraft charge requirements", packet);
        Assert.Contains("Proliferate (701.34) — background; defining rule missing", packet);
        Assert.Equal(new[] { "Flash", "Flying", "Kicker", "Proliferate", "Prowess" }, fixture.LookupRequests.Order().ToArray());
        if (allFail)
        {
            Assert.Contains("Flying (702.9) — background; defining rule missing", packet);
        }
        else
        {
            Assert.Contains("Flying (702.9) — defining rule", packet);
            Assert.Contains("Prowess (702.108) — background; defining rule missing", packet);
            Assert.Contains("Kicker (702.33) — background; defining rule missing", packet);
            Assert.Contains("Flash (0.0) — background; defining rule missing", packet);
        }

        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.DataDirectory));
    }

    /// <summary>Looks up rules for requested lines only.</summary>
    [Fact]
    public async Task BriefSkipsRuleLookupForKeywordsOnPlayedLines()
    {
        var deck = ProfileSingleCard(Card("Mystic Sanctuary", "Land", "Mark the signal for flying."));
        using var fixture = new Fixture();

        string brief = await GoldfishBrief.BuildAsync(deck, fixture, NullLogger.Instance, CancellationToken.None);

        Assert.Empty(fixture.LookupRequests);
        Assert.DoesNotContain("Mystic Sanctuary", brief);
    }

    /// <summary>Verifies that cancellation during preparation reaches the caller.</summary>
    [Fact]
    public async Task BriefPropagatesCancellationDuringLookup()
    {
        var deck = ProfileSingleCard(Card("Signals", "Sorcery", "Mark the signals for flying and prowess."));
        using var cancellation = new CancellationTokenSource();
        using var fixture = new Fixture
        {
            Lookup = _ =>
            {
                cancellation.Cancel();
                cancellation.Token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("Expected cancellation.");
            },
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            GoldfishBrief.BuildAsync(deck, fixture, NullLogger.Instance, cancellation.Token));
        Assert.Single(fixture.LookupRequests);
    }

    /// <summary>Verifies that service-side readings affect output without writing local reading files.</summary>
    [Fact]
    public async Task WebServiceAppliesReadingsWithoutWritingFiles()
    {
        using var fixture = new Fixture { IncludeComboPiece = true };
        var result = await fixture.RunServiceAsync();
        Assert.Single(result.Report.ReadingComparison!.AppliedReadings);
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.DataDirectory));
    }

    /// <summary>The table service includes the reading gap after populating deck names and read shares.</summary>
    [Fact]
    public async Task RunTableAsyncIncludesReadShareNote()
    {
        using var fixture = new Fixture();
        var service = new GoldfishPodService(new GoldfishCardLoader(fixture, fixture), fixture);
        GoldfishCard commander = Blank;
        GoldfishCard[] library = Enumerable.Repeat(Land, 60).ToArray();
        GoldfishPreparedDeck[] prepared =
        [
            new(new GoldfishDeck([commander with { Name = "Best Commander" }], library, []), [], []),
            new(new GoldfishDeck([commander with { Name = "Second Commander" }], library, []), [], []),
            new(new GoldfishDeck([commander with { Name = "Third Commander" }], library, []), [], []),
            new(new GoldfishDeck([commander with
            {
                Name = "Least Commander",
                Lines = [new GoldfishOracleLine("Mark the signal.", GoldfishLineStatus.Unread)],
            }], library, []), [], []),
        ];

        GoldfishTableResult result = await service.RunTableAsync(prepared, new TableOptions { Games = 100 });

        Assert.Equal(new[] { 1d, 1d, 1d, 0d }, result.Report.Seats.Select(seat => seat.ReadShare));
        Assert.Contains("Deck 1 (Best Commander) is 100.0% read and Deck 4 (Least Commander) is 0.0% read, so the result favors " +
            "Deck 1 because cards the simulator cannot read do nothing, and --ai-brief lists the cards to read.", result.Report.Notes);
    }

    /// <summary>Verifies that importing replaces the matching normalized line while retaining other saved entries.</summary>
    [Fact]
    public async Task ImportReplacesTheSameNormalizedLineAndPreservesOtherReadings()
    {
        const string first = "Mark the first signal.";
        const string second = "Mark the second signal.";
        using var fixture = new Fixture { IncludeComboPiece = true, ComboOracleText = $"{first}\n{second}" };
        string path = Path.Combine(fixture.DataDirectory, "import.json");
        await File.WriteAllTextAsync(path, $"[{DrainReading(first, 1)},{DrainReading(second, 2)}]");
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket 3 --ai-cards \"{path}\""));

        await File.WriteAllTextAsync(path, $"[{DrainReading("Mark  the first signal.", 3)}]");
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket 3 --ai-cards \"{path}\""));
        using var saved = JsonDocument.Parse(await File.ReadAllTextAsync(fixture.SavedPath));
        Assert.Equal(new[] { 2, 3 }, saved.RootElement.EnumerateArray().Select(entry =>
            Assert.Single(entry.GetProperty("reading").GetProperty("effects").EnumerateArray()).GetProperty("amount").GetInt32()).Order());
        using var json = fixture.ReadResult();
        Assert.Equal(2, json.RootElement.GetProperty("data").GetProperty("appliedReadings").GetArrayLength());
    }

    /// <summary>Verifies that a mixed import keeps exact entries aligned with their source JSON.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MixedImportKeepsExactReadingsAndPairsThemWithTheirOwnJson(bool exactFirst)
    {
        const string first = "Mark the first signal.";
        const string second = "Mark the second signal.";
        using var fixture = new Fixture { IncludeComboPiece = true, ComboOracleText = $"{first}\n{second}" };
        string path = Path.Combine(fixture.DataDirectory, "import.json");
        string approximate = ApproximateReading(first);
        string exact = DrainReading(first, 1);
        string other = DrainReading(second, 2);
        await File.WriteAllTextAsync(path, exactFirst ? $"[{exact},{approximate},{other}]" : $"[{approximate},{exact},{other}]");
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket 3 --ai-cards \"{path}\""));
        using var imported = fixture.ReadResult();
        Assert.Contains("kept the exact reading", Warning(imported));

        using var saved = JsonDocument.Parse(await File.ReadAllTextAsync(fixture.SavedPath));
        var readings = saved.RootElement.EnumerateArray().Select(entry => entry.GetProperty("reading")).ToArray();
        Assert.Equal(new[] { first, second }, readings.Select(reading => reading.GetProperty("line").GetString()));
        Assert.All(readings, reading => Assert.Equal("effects", reading.GetProperty("outcome").GetString()));
        Assert.Equal(0, await fixture.InvokeAsync("--bracket 3"));
        using var reloaded = fixture.ReadResult();
        Assert.Equal(2, reloaded.RootElement.GetProperty("data").GetProperty("appliedReadings").GetArrayLength());
    }

    /// <summary>Verifies that current exact reading text wins when saved and imported entries compete.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SavedAndImportedReadingsPreferCurrentExactText(bool saveExact, bool stale)
    {
        const string line = "Mark the first signal.";
        using var original = new Fixture { IncludeComboPiece = true, ComboOracleText = line };
        string path = Path.Combine(original.DataDirectory, "import.json");
        string exact = DrainReading(line, 1);
        string approximate = ApproximateReading(line);
        await File.WriteAllTextAsync(path, $"[{(saveExact ? exact : approximate)}]");
        Assert.Equal(0, await original.InvokeAsync($"--bracket 3 --ai-cards \"{path}\""));

        using var changed = new Fixture
        {
            IncludeComboPiece = true,
            ComboOracleText = stale ? line + "\nMark another signal." : line,
        };
        File.Copy(original.SavedPath, changed.SavedPath);
        await File.WriteAllTextAsync(path, $"[{(saveExact ? approximate : exact)}]");
        Assert.Equal(0, await changed.InvokeAsync($"--bracket 3 --ai-cards \"{path}\""));
        using var response = changed.ReadResult();
        if (saveExact)
        {
            Assert.Contains(stale ? "saved AI card reading is stale" : "kept the saved exact reading", Warning(response));
        }

        using var saved = JsonDocument.Parse(await File.ReadAllTextAsync(changed.SavedPath));
        Assert.Equal(stale ? "approximate" : "effects", Assert.Single(saved.RootElement.EnumerateArray())
            .GetProperty("reading").GetProperty("outcome").GetString());
        Assert.Equal(0, await changed.InvokeAsync("--bracket 3"));
        using var reloaded = changed.ReadResult();
        Assert.Single(reloaded.RootElement.GetProperty("data").GetProperty("appliedReadings").EnumerateArray());
    }

    /// <summary>Replaces a stale saved search and preserves stale entries for other cards.</summary>
    [Fact]
    public async Task RewordedSearchReplacesOnlyTheUpdatedCardsStaleReading()
    {
        const string oldLine = "Choose a color.";
        const string newLine = "Choose a number.";
        const string otherName = "Other Tutor";
        const string otherLine = "Mark the other signal.";
        using var original = new Fixture
        {
            IncludeComboPiece = true,
            ComboOracleText = oldLine,
            Payoff = new ScryfallCard(otherName, "{0}", "Sorcery", otherLine, null, null, [], [], null, null, null),
        };
        string path = Path.Combine(original.DataDirectory, "import.json");
        await File.WriteAllTextAsync(path, $"[{SearchReading("Combo Piece", oldLine)},{SearchReading(otherName, otherLine)}]");
        Assert.Equal(0, await original.InvokeAsync($"--bracket 3 --ai-cards \"{path}\""));

        using var changed = new Fixture
        {
            IncludeComboPiece = true,
            ComboOracleText = newLine,
            Payoff = new ScryfallCard(otherName, "{0}", "Sorcery", "Mark a different signal.", null, null, [], [], null, null, null),
        };
        File.Copy(original.SavedPath, changed.SavedPath);
        string originalContents = await File.ReadAllTextAsync(original.SavedPath);

        await File.WriteAllTextAsync(path, $"[{SearchReading("Combo Piece", oldLine)}]");
        Assert.Equal(0, await changed.InvokeAsync($"--bracket 3 --ai-cards \"{path}\""));
        Assert.Equal(originalContents, await File.ReadAllTextAsync(changed.SavedPath));

        await File.WriteAllTextAsync(path, $"[{SearchReading("Combo Piece", newLine)}]");
        Assert.Equal(0, await changed.InvokeAsync($"--bracket 3 --ai-cards \"{path}\""));
        using var imported = changed.ReadResult();
        Assert.Contains(imported.RootElement.GetProperty("warnings").EnumerateArray(),
            warning => warning.GetString()!.Contains("Combo Piece: saved AI card reading is stale", StringComparison.Ordinal));
        string applied = Assert.Single(imported.RootElement.GetProperty("data").GetProperty("appliedReadings").EnumerateArray()).GetRawText();
        Assert.Contains("Combo Piece: you search your library", applied);

        using var saved = JsonDocument.Parse(await File.ReadAllTextAsync(changed.SavedPath));
        using var previous = JsonDocument.Parse(originalContents);
        var entries = saved.RootElement.EnumerateArray().ToDictionary(entry =>
            entry.GetProperty("reading").GetProperty("card").GetString()!);
        Assert.Equal(2, entries.Count);
        Assert.Equal(newLine, entries["Combo Piece"].GetProperty("reading").GetProperty("line").GetString());
        Assert.Equal(previous.RootElement.EnumerateArray().Single(entry =>
            entry.GetProperty("reading").GetProperty("card").GetString() == otherName).GetRawText(), entries[otherName].GetRawText());

        Assert.Equal(0, await changed.InvokeAsync("--bracket 3"));
        using var reloaded = changed.ReadResult();
        Assert.Equal(applied, Assert.Single(reloaded.RootElement.GetProperty("data").GetProperty("appliedReadings").EnumerateArray()).GetRawText());

        static string SearchReading(string card, string line) => $$"""
            {"card":"{{card}}","line":"{{line}}","outcome":"effects",
             "effects":[{"kind":"search","trigger":"resolution","types":["artifact"],"to":"hand"}]}
            """;
    }

    /// <summary>Saved token kinds, typed events and opponent cast chance survive reloading.</summary>
    [Fact]
    public async Task TokenAndOpponentReadingsRoundTrip()
    {
        const string line = "Mark the signal.";
        using var fixture = new Fixture { IncludeComboPiece = true, ComboOracleText = line };
        string path = Path.Combine(fixture.DataDirectory, "import.json");
        const string json = """
            [{"card":"Combo Piece","line":"Mark the signal.","outcome":"approximate","reason":"Estimated value.",
              "effects":[{"kind":"clue","trigger":"opponentCastsSpell","amount":1,"chance":0.5},
                         {"kind":"food","trigger":"tokenMade","tokenType":"clue","amount":1},
                         {"kind":"blood","trigger":"tokenSacrificed","tokenType":"food","amount":1}]}]
            """;
        await File.WriteAllTextAsync(path, json);
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket 3 --ai-cards \"{path}\""));
        using var imported = fixture.ReadResult();
        var importedReadings = imported.RootElement.GetProperty("data").GetProperty("appliedReadings");
        Assert.Single(importedReadings.EnumerateArray());

        using var saved = JsonDocument.Parse(await File.ReadAllTextAsync(fixture.SavedPath));
        using var expected = JsonDocument.Parse(json);
        var entry = Assert.Single(saved.RootElement.EnumerateArray()).GetProperty("reading");
        Assert.Equal(expected.RootElement[0].GetProperty("effects").GetRawText(), entry.GetProperty("effects").GetRawText());

        Assert.Equal(0, await fixture.InvokeAsync("--bracket 3"));
        using var reloaded = fixture.ReadResult();
        Assert.Equal(importedReadings.GetRawText(),
            reloaded.RootElement.GetProperty("data").GetProperty("appliedReadings").GetRawText());
    }

    /// <summary>Saved cost reductions retain the filter and description.</summary>
    [Fact]
    public async Task CostReductionReadingRoundTrips()
    {
        const string line = "Mark the signal.";
        using var fixture = new Fixture { IncludeComboPiece = true, ComboOracleText = line };
        string path = Path.Combine(fixture.DataDirectory, "import.json");
        const string json = """
            [{"card":"Combo Piece","line":"Mark the signal.","outcome":"approximate","reason":"Estimated discount.",
              "effects":[{"kind":"spellsCostLess","trigger":"continuous","spells":"artifact","amount":2}]}]
            """;
        await File.WriteAllTextAsync(path, json);
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket 3 --ai-cards \"{path}\""));
        using var imported = fixture.ReadResult();
        var applied = imported.RootElement.GetProperty("data").GetProperty("appliedReadings");
        Assert.Contains("your artifact spells cost 2 less generic mana", Assert.Single(applied.EnumerateArray()).GetString()!);

        using var saved = JsonDocument.Parse(await File.ReadAllTextAsync(fixture.SavedPath));
        using var expected = JsonDocument.Parse(json);
        var entry = Assert.Single(saved.RootElement.EnumerateArray()).GetProperty("reading");
        Assert.Equal(expected.RootElement[0].GetProperty("effects").GetRawText(), entry.GetProperty("effects").GetRawText());

        Assert.Equal(0, await fixture.InvokeAsync("--bracket 3"));
        using var reloaded = fixture.ReadResult();
        Assert.Equal(applied.GetRawText(),
            reloaded.RootElement.GetProperty("data").GetProperty("appliedReadings").GetRawText());
    }

    /// <summary>Profiles one fixture card and returns its native Goldfish representation.</summary>
    private static GoldfishDeck ProfileSingleCard(ScryfallCardData card) => GoldfishCardProfiler.Profile([
        new() { Card = card, Quantity = 1 },
        new() { Card = Card("Forest", "Basic Land — Forest", "({T}: Add {G}.)") with { ProducedMana = ["G"] }, Quantity = 59 },
        new()
        {
            Card = Card("Isamaru, Hound of Konda", "Legendary Creature — Dog", "", "{W}", 1) with { Power = "2" },
            Quantity = 1,
            IsCommander = true,
        },
    ]);

    /// <summary>Creates the requested card fixture with the supplied Oracle text and printing characteristics.</summary>
    private static ScryfallCardData Card(string name, string type, string oracle, string? cost = null, double value = 0) =>
        new() { Name = name, TypeLine = type, OracleText = oracle, ManaCost = cost, Cmc = value };

    private static GoldfishCard Blank => new() { Name = "Blank", CastingCost = new GoldfishCard.Cost { IsPayable = false } };

    private static GoldfishCard Land => new()
    {
        Name = "Plains",
        IsLand = true,
        HasLandFace = true,
        IsBasicLand = true,
        EntersUntapped = true,
        LandMana = new GoldfishCard.Mana(GoldfishCard.ManaColor.White, 1),
        LandTypes = GoldfishCard.ManaColor.White,
        IsModelled = true,
        Types = GoldfishCard.CardType.Land,
    };

    /// <summary>Creates an approximate reading payload for the specified fixture card and line.</summary>
    internal static string ApproximateReading(string line) => $$"""
        {"card":"Combo Piece","line":"{{line}}","outcome":"approximate","reason":"Estimated value.",
         "effects":[{"kind":"draw","trigger":"resolution","amount":1.3}]}
        """;

    /// <summary>Verifies that merging saved and imported readings enforces the combined card limit.</summary>
    [Fact]
    public async Task MergeRejectsACombinedSetThatExceedsTheCardLimit()
    {
        const string first = "Mark the first signal.";
        const string second = "Mark the second signal.";
        using var fixture = new Fixture { IncludeComboPiece = true, ComboOracleText = $"{first}\n{second}" };
        string path = Path.Combine(fixture.DataDirectory, "import.json");
        await File.WriteAllTextAsync(path, $"[{DrainReading(first, 3)}]");
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket 3 --ai-cards \"{path}\""));
        byte[] before = await File.ReadAllBytesAsync(fixture.SavedPath);

        await File.WriteAllTextAsync(path, $"[{DrainReading(second, 3)}]");
        Assert.Equal(AgentToolExitCodes.ToolError, await fixture.InvokeAsync($"--bracket 3 --ai-cards \"{path}\""));
        Assert.Contains("Merged AI card readings are invalid", fixture.Error);
        Assert.Contains("$[1].effects: card \\u0027Combo Piece\\u0027 exceeds four effects or five total drain.", fixture.Error);
        Assert.Equal(before, await File.ReadAllBytesAsync(fixture.SavedPath));
    }

    /// <summary>Creates a drain reading payload for the supplied card and Oracle line.</summary>
    private static string DrainReading(string line, int amount) => $$"""
        {"card":"Combo Piece","line":"{{line}}","outcome":"effects",
         "effects":[{"kind":"drain","trigger":"resolution","amount":{{amount}},"opponents":"each"}]}
        """;

    /// <summary>Creates one fixture rules entry for a brief lookup.</summary>
    private static MechanicLookupResult Rule(string name, string number, string matchType) =>
        new(name, true, name, number, matchType, "Invented rule text.", "Invented summary.", "https://example.test", null);

    /// <summary>Adapts the real Goldfish service for fixture preparation, settings, and execution checks.</summary>
    private sealed class TestGoldfishService(GoldfishPodService service, bool prepareOnly, GoldfishLearnSettings? settings)
        : IGoldfishPodService
    {
        /// <summary>Prepares a one-deck request through the wrapped service.</summary>
        public Task<GoldfishPreparedDeck> PrepareAsync(string deckSource, string? commander = null, CancellationToken cancellationToken = default) =>
            service.PrepareAsync(deckSource, commander, cancellationToken);

        /// <summary>Prepares a named table request through the wrapped service.</summary>
        public Task<IReadOnlyList<GoldfishPreparedDeck>> PrepareTableAsync(IReadOnlyList<string> deckSources,
            CancellationToken cancellationToken = default) => service.PrepareTableAsync(deckSources, cancellationToken);

        /// <summary>Rejects any unexpected table simulation during the service test.</summary>
        public Task<GoldfishTableResult> RunTableAsync(IReadOnlyList<GoldfishPreparedDeck> prepared, TableOptions options,
            CancellationToken cancellationToken = default, IReadOnlyList<GoldfishReadingResult>? readings = null) =>
            throw new InvalidOperationException("The simulator must not start.");

        /// <summary>Rejects a source-string simulation that bypasses preparation.</summary>
        public Task<GoldfishPodResult> RunAsync(string deckSource, GoldfishOptions options, string? commander = null,
            CancellationToken cancellationToken = default, GoldfishReadingResult? readings = null) =>
            throw new InvalidOperationException("The simulator must not start.");

        /// <summary>Runs the prepared deck with fixture learning settings unless the test permits preparation only.</summary>
        public Task<GoldfishPodResult> RunAsync(GoldfishPreparedDeck prepared, GoldfishOptions options,
            CancellationToken cancellationToken = default, GoldfishReadingResult? readings = null) =>
            prepareOnly ? throw new InvalidOperationException("The simulator must not start.")
                : service.RunAsync(prepared, options with { LearnSettings = settings }, cancellationToken, readings);
    }

    /// <summary>Creates a fixture warning for report assertions.</summary>
    private static string Warning(JsonDocument json) =>
        Assert.Single(json.RootElement.GetProperty("warnings").EnumerateArray()).GetString()!;

    /// <summary>Hosts an isolated Goldfish tool invocation with stub deck, card, and combo resolution.</summary>
    internal sealed class Fixture : IDisposable, IDeckEntryLoader, IScryfallCardResolver, ICommanderSpellbookService, ICompleteComboLookup, IMechanicLookupService
    {
        private static readonly ScryfallCard Commander = new(
            "Test Commander", "{0}", "Legendary Creature — Fish", null, "0", "1", [], [], null, null, null);
        private static readonly ScryfallCard Island = new(
            "Island", null, "Basic Land — Island", "({T}: Add {U}.)", null, null, [], ["U"], null, null, null, ProducedMana: ["U"]);
        private static readonly ScryfallCard ComboPiece = new(
            "Combo Piece", "{0}", "Sorcery", "You get a poison counter.", null, null, [], [], null, null, null);

        private readonly StringWriter _stdout = new();
        private readonly StringWriter _stderr = new();
        public string DataDirectory { get; } = Directory.CreateTempSubdirectory("goldfish-tests-").FullName;
        public string SavedPath => Path.Combine(DataDirectory, "goldfish-card-readings.json");
        public bool PrepareOnly { get; init; }
        public IGoldfishSwapService? SwapService { get; init; }
        public ISwapTestRunner? SwapRunner { get; init; }
        public Action<IServiceCollection>? ConfigureServices { get; init; }
        public GoldfishLearnSettings? LearnSettings { get; init; }
        public bool NameCommandersBySource { get; init; }
        public string? TableFailure { get; init; }
        public List<string> LoadedSources { get; } = [];
        private ScryfallCard _currentCommander = Commander;
        public string? ComboOracleText { get; init; }
        public Func<string, MechanicLookupResult>? Lookup { get; init; }
        public List<string> LookupRequests { get; } = [];

        public string Error => _stdout.ToString() + _stderr;
        public bool OmitCommander { get; init; }
        public bool OmitCommanderFromLookup { get; init; }
        public bool ProvideCommanderInFallback { get; init; }
        public bool IncludeUnknown { get; init; }
        public bool IncludeComboPiece { get; init; }
        public string IslandDeckName { get; init; } = "Island";
        public ScryfallCard? ReplacementCard { get; init; }
        public ScryfallCard? Payoff { get; init; }
        public ScryfallCard? Candidate { get; init; }
        public int LibrarySize { get; init; } = 60;
        public CommanderSpellbookResult? SpellbookResult { get; init; } = new([], []);
        public List<string> FallbackRequests { get; } = [];
        public IReadOnlyList<DeckEntry> SpellbookEntries { get; private set; } = [];

        /// <summary>Invokes the tool with the fixture source and requested arguments.</summary>
        public async Task<int> InvokeAsync(string arguments = "", int? games = 100, string deckArguments = "--deck -")
        {
            string gameOption = games is int count ? $"--games {count}" : "";
            return await InvokeToolAsync($"goldfish --knowledge-source local {deckArguments} {gameOption} {arguments}");
        }

        /// <summary>Runs the selected tool request and captures its structured result.</summary>
        public async Task<int> InvokeToolAsync(string arguments)
        {
            _stdout.GetStringBuilder().Clear();
            _stderr.GetStringBuilder().Clear();
            using var stdin = new StringReader("60 Island");
            var root = new RootCommand
            {
                AgentToolCommands.Build(BuildHost, (_, _) => Task.CompletedTask,
                    name => name == "MTG_DATA_DIR" ? DataDirectory : null, _stdout, _stderr, stdin),
            };
            return await root.InvokeAsync($"tool {arguments}");
        }

        /// <summary>Records the requested keyword or mechanic and returns its configured fixture data.</summary>
        public Task<MechanicLookupResult> LookupAsync(string mechanicName, CancellationToken cancellationToken = default)
        {
            LookupRequests.Add(mechanicName);
            return Task.FromResult(Lookup?.Invoke(mechanicName) ?? throw new InvalidOperationException("Invented lookup failure."));
        }

        /// <summary>Runs the underlying service directly for service-level assertions.</summary>
        public async Task<GoldfishPodResult> RunServiceAsync()
        {
            await using var host = BuildHost(new(AgentKnowledgeSource.Local, DataDirectory, AgentToolInvocation.DefaultContentRoot, null));
            await using var scope = host.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<IGoldfishPodService>();
            return await service.RunAsync("60 Island", new GoldfishOptions { Brackets = [3], Games = 100 },
                readings: GoldfishReadingReader.Read(DrawReading));
        }

        /// <summary>Deserializes the structured Goldfish result from a successful tool response.</summary>
        public JsonDocument ReadResult() => JsonDocument.Parse(_stdout.ToString());

        /// <summary>Builds the test host with deterministic deck, card, and Spellbook providers.</summary>
        internal ServiceProvider BuildHost(AgentToolHostOptions options)
        {
            var services = new ServiceCollection();
            services.AddSingleton(options);
            services.AddDeckFlowToolServices(options.ContentRoot);
            services.AddSingleton<IDeckEntryLoader>(this);
            services.AddSingleton<IScryfallCardResolver>(this);
            services.AddSingleton<ICommanderSpellbookService>(this);
            services.AddMemoryCache();
            services.AddSingleton<ICompleteComboLookup>(this);
            services.AddSingleton<IFeatureFlagCache>(new DeckFlow.CLI.Agent.AgentCommandFeatureFlags(new Dictionary<string, bool>()));
            services.AddSingleton<IMechanicLookupService>(this);
            if (SwapService is not null)
            {
                services.AddSingleton(SwapService);
            }

            if (SwapRunner is not null)
            {
                services.AddSingleton(SwapRunner);
            }

            if (PrepareOnly || LearnSettings is not null)
            {
                services.AddSingleton<IGoldfishPodService>(provider =>
                    new TestGoldfishService(ActivatorUtilities.CreateInstance<GoldfishPodService>(provider), PrepareOnly, LearnSettings));
            }
            ConfigureServices?.Invoke(services);
            return services.BuildServiceProvider();
        }

        /// <summary>Loads the configured fixture deck for the supplied source reference.</summary>
        public Task<DeckSourceLoadResult> LoadFromSourceAsync(string deckSource,
            UnrecognizedPasteBehavior unrecognizedBehavior = UnrecognizedPasteBehavior.ThrowNotRecognized,
            CancellationToken cancellationToken = default)
        {
            LoadedSources.Add(deckSource);
            bool badDeck = deckSource == "https://example.test/bad";
            if (badDeck && TableFailure == "load")
            {
                throw new InvalidOperationException("Deck list unavailable.");
            }

            _currentCommander = NameCommandersBySource && Uri.TryCreate(deckSource, UriKind.Absolute, out var url)
                ? Commander with { Name = $"Commander {url.Segments[^1]}" }
                : Commander;
            List<DeckEntry> entries =
            [
                Entry(IslandDeckName, LibrarySize - (IncludeUnknown ? 1 : 0) - (IncludeComboPiece && !OmitCommander ? 1 : 0) - (Payoff is null ? 0 : 1)),
            ];
            if (!OmitCommander && !(badDeck && TableFailure == "commander"))
            {
                entries.Insert(0, Entry(_currentCommander.Name, 1, "commander"));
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

        /// <summary>Returns fixture cards for the requested collection identifiers.</summary>
        public Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(
            RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted)
        {
            List<ScryfallCard> cards = [Island];
            if (!OmitCommander && !OmitCommanderFromLookup && !ProvideCommanderInFallback)
            {
                cards.Add(_currentCommander);
            }

            if (IncludeComboPiece)
            {
                cards.Add(ComboOracleText is null ? ComboPiece : ComboPiece with { OracleText = ComboOracleText });
            }

            if (Payoff is not null)
            {
                cards.Add(Payoff);
            }

            if (Candidate is not null)
            {
                cards.Add(Candidate);
            }

            return Task.FromResult(new RestResponse<ScryfallCollectionResponse>(request)
            {
                StatusCode = HttpStatusCode.OK,
                Data = new ScryfallCollectionResponse(cards, null),
            });
        }

        /// <summary>Returns a fixture card through fallback name resolution.</summary>
        public Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken)
        {
            FallbackRequests.Add(cardName);
            if (ReplacementCard?.Name == cardName)
            {
                return Task.FromResult<ScryfallCard?>(ReplacementCard);
            }

            return Task.FromResult(ProvideCommanderInFallback && cardName == Commander.Name ? Commander : null);
        }

        /// <summary>Resolves the requested single card through the fixture source.</summary>
        public Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        /// <summary>Returns a fixture card through fallback printing resolution.</summary>
        public Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        /// <summary>Returns the configured Spellbook fixture response.</summary>
        public Task<CommanderSpellbookResult?> FindCombosAsync(
            IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken = default)
        {
            SpellbookEntries = entries;
            return Task.FromResult(SpellbookResult);
        }

        /// <summary>Returns the configured combo result or a completed empty scan.</summary>
        public async Task<CommanderSpellbookResult?> FindAllCombosAsync(
            IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken = default) =>
            await FindCombosAsync(entries, cancellationToken)
            ?? new CommanderSpellbookResult([], []) { IncludedComboScanComplete = true };

        /// <summary>Rejects the unused direct deck-loading path.</summary>
        public Task<List<DeckEntry>> LoadAsync(DeckLoadRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        /// <summary>Rejects any unexpected call to commander deck-size validation.</summary>
        public void ValidateCommanderDeckSize(string systemName, IReadOnlyList<DeckEntry> entries, int requiredDeckSize = 100) =>
            throw new NotSupportedException();

        /// <summary>Releases the fixture and deletes its temporary files.</summary>
        public void Dispose()
        {
            _stdout.Dispose();
            _stderr.Dispose();
            Directory.Delete(DataDirectory, recursive: true);
        }

        /// <summary>Builds a deck entry with the supplied card name and quantity.</summary>
        private static DeckEntry Entry(string name, int quantity, string board = "mainboard") => new()
        {
            Name = name,
            NormalizedName = name.ToLowerInvariant(),
            Board = board,
            Quantity = quantity,
        };
    }
}
