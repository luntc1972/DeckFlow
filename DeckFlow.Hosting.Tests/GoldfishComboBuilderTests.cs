using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.Goldfish;

namespace DeckFlow.Hosting.Tests;

/// <summary>Catalog filtering for verified table engine payoffs.</summary>
public sealed class GoldfishComboBuilderTests
{
    private const string Took = "Peregrin Took";
    private const string Vending = "Nuka-Cola Vending Machine";
    private const string Lonis = "Lonis, Genetics Expert";
    private const string Extruder = "Extruder";
    private const string Bill = "Bristly Bill, Spine Sower";
    private const string Jaheira = "Jaheira, Friend of the Forest";
    private const string Manufactor = "Academy Manufactor";
    private const string Ballista = "Walking Ballista";
    private const string Rosie = "Rosie Cotton of South Lane";
    private const string Altar = "Altar of the Brood";

    [Theory]
    [InlineData("Near-infinite card draw", Took, Vending)]
    [InlineData("Infinite +1/+1 counters", Lonis, Extruder)]
    [InlineData("Win the game", Took, Vending)]
    [InlineData("Win the game", Extruder, Lonis)]
    [InlineData("Win the game", Vending, Extruder, Manufactor)]
    [InlineData("Win the game", Bill, Lonis, Jaheira)]
    [InlineData("Win the game", Manufactor, Bill, Lonis)]
    public void Build_RegisteredLoop_RequiresEnabledPiecesAndVerifiedConverter(string result, params string[] names)
    {
        VerifyLoop(result, names, Altar);
        VerifyLoop(result, names, Ballista);
    }

    private static void VerifyLoop(string result, string[] names, string payoff)
    {
        var rules = GoldfishCardRules.Default;
        bool needsCounters = payoff == Ballista && names.Contains(Took);
        var roles = needsCounters ? names.Append(Rosie) : names;
        var entries = roles.Append(payoff).Select(Fixture).ToArray();
        var index = new ScryfallCardNameIndex();
        foreach (var entry in entries)
        {
            index.Add(entry.Card);
        }
        var catalog = new CommanderSpellbookResult([new SpellbookCombo(names, [result], "")], []);
        var (_, cards) = GoldfishCardProfiler.ProfileCards(entries, GoldfishCardRules.Default);
        var (combos, skipped) = GoldfishComboBuilder.Build(catalog, cards, index, rules, table: true);

        Assert.Equal(result == "Win the game", Assert.Single(combos).Results.HasFlag(GoldfishComboResult.Win));
        Assert.Empty(skipped);
        var solo = GoldfishComboBuilder.Build(catalog, cards, index, rules, table: false);
        Assert.Empty(solo.Combos);
        var excluded = Assert.Single(solo.Skipped);
        Assert.Equal("only supported in table games", excluded.Reason);
        Assert.True(excluded.NoSupportedPayoff);
        var filler = new GoldfishCard { Name = "Blank" };
        var deck = new GoldfishDeck([filler], [.. cards, .. Enumerable.Repeat(filler, 60 - cards.Count)], combos, rules);
        var attempt = Assert.Single(deck.Facts.TableComboAttempts);
        Assert.Same(rules.ComboPolicy.FindLoop(names), attempt.Replay);
        Assert.Equal(payoff, attempt.Payoff);
        Assert.Equal(needsCounters, attempt.CardNames.Contains(Rosie));

        VerifyUnavailable(cards.Where(card => card.Name != payoff).ToArray());
        foreach (string name in roles)
        {
            VerifyUnavailable(cards.Select(card => card.Name == name ? card with { Effects = [] } : card).ToArray());
        }

        void VerifyUnavailable(GoldfishCard[] unavailable)
        {
            foreach (bool table in new[] { true, false })
            {
                var missing = GoldfishComboBuilder.Build(catalog, unavailable, index, rules, table);
                Assert.Empty(missing.Combos);
                var reason = Assert.Single(missing.Skipped);
                Assert.True(reason.NoSupportedPayoff);
                Assert.Equal(table ? "the loop requires enabled abilities and a supported payoff" : "only supported in table games",
                    reason.Reason);
            }
        }
    }

    private static DeckCardEntry Fixture(string name) => name switch
    {
        Ballista => new DeckCardEntry
        {
            Card = new ScryfallCardData
            {
                Name = Ballista,
                TypeLine = "Artifact Creature — Construct",
                ManaCost = "{X}{X}",
                Power = "0",
                Toughness = "0",
                OracleText = "This creature enters with X +1/+1 counters on it.\n{4}: Put a +1/+1 counter on this creature.\n"
                    + "Remove a +1/+1 counter from this creature: It deals 1 damage to any target.",
            },
            Quantity = 1,
        },
        Rosie => Entry(Rosie, "Creature", "When Rosie Cotton enters, create a Food token.\n"
            + "Whenever you create a token, put a +1/+1 counter on target creature you control other than Rosie Cotton."),
        Took => Entry(Took, "Creature",
            "If one or more tokens would be created under your control, those tokens plus an additional Food token are created instead."
            + "\nSacrifice three Foods: Draw a card."),
        Vending => Entry(Vending, "Artifact",
            "{1}, {T}: Create a Food token."
            + "\nWhenever you sacrifice a Food, create a tapped Treasure token."),
        Lonis => Entry(Lonis, "Creature",
            "Evolve"
            + "\nWhenever one or more +1/+1 counters are put on Lonis, investigate that many times."
            + "\nWhenever you sacrifice a Clue, put a +1/+1 counter on another target creature you control."),
        Extruder => Entry(Extruder, "Artifact Creature",
            "Echo {4}"
            + "\nSacrifice an artifact: Put a +1/+1 counter on target creature."),
        Bill => Entry(Bill, "Creature",
            "Landfall — Whenever a land you control enters, put a +1/+1 counter on target creature."
            + "\n{3}{G}{G}: Double the number of +1/+1 counters on each creature you control."),
        Jaheira => Entry(Jaheira, "Creature",
            "Tokens you control have \"{T}: Add {G}.\""),
        Manufactor => Entry(Manufactor, "Artifact Creature",
            "If you would create a Clue, Food, or Treasure token, instead create one of each."),
        Altar => Entry(Altar, "Artifact",
            "Whenever another permanent you control enters, each opponent mills a card."),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    private static DeckCardEntry Entry(string name, string type, string text) => new()
    {
        Card = new ScryfallCardData { Name = name, TypeLine = type, OracleText = text },
        Quantity = 1,
    };
}
