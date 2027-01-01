using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using ScryfallFaceData = DeckFlow.Core.Manabase.ScryfallFaceData;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishSpellResolutionTests
{
    private const string Vision = "Silundi Vision // Silundi Isle";
    private const string Local = "Local Glimpse";
    private const string Line = "Look at the top six cards of your library. You may reveal an instant or sorcery card from among them and put it into your hand. Put the rest on the bottom of your library in a random order.";
    private static readonly string LocalLine = Line.Replace("six", "four");
    private static readonly GoldfishCard Instant = Spell("First instant", 1) with { Types = CardType.Instant };
    private static readonly GoldfishCard Sorcery = Spell("First sorcery", 1) with { Types = CardType.Sorcery };

    private static GoldfishCardRules LocalLookup() => LocalRules($$"""
        { "card":"Local Glimpse", "note":"First matching spell in the top four.",
          "rules":[{ "line":"{{LocalLine}}", "when":"spellResolution", "do":[
            { "action":"lookAtTop", "count":4, "find":{"anyOf":[{"types":["instant"]},{"types":["sorcery"]}]},
              "pick":"first", "take":1, "rest":"bottomRandom" }
          ] }] }
        """);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Cast_PrintedLookup_TakesFirstMatchOnceWithoutDrawingOrSearching(bool stack, bool local)
    {
        var rules = local ? LocalLookup() : GoldfishCardRules.Default;
        var spell = Printed(rules, local);
        Assert.Single(spell.Rules);
        var listener = TableTestDecks.Creature("Draw listener", 1,
            new Effect(EffectKind.LifeGain, Trigger.CardDrawn, 1), new Effect(EffectKind.LifeGain, Trigger.SecondCardDrawn, 1));
        var archivist = Assert.Single(Profile(Card("Archivist of Oghma", "Creature — Halfling Cleric",
            "Flash\nWhenever an opponent searches their library, you gain 1 life and draw a card.", "{1}{W}", 2)).Library,
            card => card.Name == "Archivist of Oghma");
        var deck = Deck([Blank], [spell, listener, Blank, Blank, Blank, Blank, Blank,
            Land, local ? Instant : Sorcery, local ? Sorcery : Instant, Blank, Blank, Land, Instant]) with
        {
            CardRules = rules,
        };
        OnTable(deck, Deck([Blank], [archivist]), stack, (player, rival) =>
        {
            Assert.True(player.Hand.Remove(2));
            player.Resolve(2);
            Assert.True(rival.Hand.Remove(1));
            rival.Resolve(1);
            double life = player.Driver.Life;
            double rivalLife = rival.Driver.Life;
            int rivalHand = rival.Hand.Count;
            int hand = player.Hand.Count;
            int remaining = player.Library.Length;
            Assert.Equal(8, player.TopCard);

            Assert.True(CastPaid(player));

            Assert.Equal(hand, player.Hand.Count);
            Assert.Contains(9, player.Hand);
            Assert.DoesNotContain(10, player.Hand);
            Assert.Equal(remaining - 1, player.Library.Length);
            Assert.Equal(local ? 12 : 14, player.TopCard);
            int[] bottom = local ? [8, 10, 11] : [8, 10, 11, 12, 13];
            Assert.Equal(bottom, player.Library[..bottom.Length].ToArray().Order().ToArray());
            Assert.Equal(life, player.Driver.Life);
            Assert.Equal(rivalLife, rival.Driver.Life);
            Assert.Equal(rivalHand, rival.Hand.Count);
        });
    }

    [Fact]
    public void Cast_CounteredVision_SpendsBothCostsAndLeavesLibraryUntouched()
    {
        var spell = Printed(GoldfishCardRules.Default);
        var deck = Deck([Blank], [spell, Blank, Blank, Blank, Blank, Blank, Blank, Sorcery]);
        var rivalDeck = Deck([Blank], [TableAnswerTestDecks.Interaction("Counter target spell."), TableAnswerTestDecks.Island]);
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 1)) { UseCardModels = true };
        OnTable(deck, rivalDeck, true, (player, rival) =>
        {
            Assert.True(rival.Hand.Remove(2));
            rival.EnterLand(2);
            var library = player.Library.ToArray();
            Assert.False(CastPaid(player));
            Assert.Equal(0, pilot.UnusedAnswers);
            Assert.Equal(StackOutcome.Countered, pilot.RootOutcome);
            Assert.True(Assert.Single(rival.Board).Tapped);
            Assert.DoesNotContain(1, rival.Hand);
            Assert.DoesNotContain(1, player.Hand);
            Assert.Equal(0, player.Mana.Available);
            Assert.Equal(library, player.Library.ToArray());
        }, pilot);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void PlayLand_ReverseFace_EntersTappedWithoutResolvingFront(bool stack, bool disabled)
    {
        var rules = disabled ? Disabled(Vision) : GoldfishCardRules.Default;
        var spell = Printed(rules);
        Assert.False(spell.IsLand);
        Assert.True(spell.HasLandFace);
        Assert.Equal(ManaColor.Blue, spell.LandMana.Colors);
        var deck = Deck([Blank], [spell, Blank, Blank, Blank, Blank, Blank, Blank, Instant]) with { CardRules = rules };
        OnTable(deck, Deck([Blank], []), stack, (player, _) =>
        {
            var library = player.Library.ToArray();
            Assert.True(player.Policy.PlayLand());

            var land = Assert.Single(player.Board);
            Assert.True(land.Land);
            Assert.True(land.Tapped);
            Assert.Equal(0, player.SpellsCastThisTurn);
            Assert.Equal(library, player.Library.ToArray());
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Cast_DisabledLookup_SkipsPrintedAndSparseSelection(bool local, bool sparse)
    {
        var rules = Disabled(local ? Local : Vision);
        var card = sparse ? Instant with { Name = Vision } : Printed(rules, local);
        var player = Player(rules, card, [Sorcery]);
        var library = player.Library.ToArray();
        Assert.True(player.Cast(1, free: true));
        Assert.DoesNotContain(8, player.Hand);
        Assert.Equal(library, player.Library.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_SparseVisionWithShortLibrary_TakesAtMostOneMatch(bool match)
    {
        var player = Player(GoldfishCardRules.Default, Instant with { Name = Vision },
            [.. Enumerable.Repeat(Blank, 52), match ? Instant : Blank]);
        player.MillFromTop(player.Library.Length - 3);
        int top = player.TopCard;
        Assert.Equal(match, player.Card(top + 2).IsInstantOrSorcerySpell);
        Assert.True(player.Cast(1, free: true));
        Assert.Equal(match ? 2 : 3, player.Library.Length);
        Assert.Equal(match, player.Hand.Contains(top + 2));
        Assert.Equal(Enumerable.Range(top, match ? 2 : 3).ToArray(), player.Library.ToArray().Order().ToArray());
    }

    [Fact]
    public void Cast_SparseVisionMiss_RandomizesExactlySixCardsReproducibly()
    {
        static int[] Bottom(int seed)
        {
            var player = Player(GoldfishCardRules.Default, Instant with { Name = Vision },
                [Blank, Land, Blank, Land, Blank, Land, Sorcery], seed);
            int remaining = player.Library.Length;
            Assert.True(player.Cast(1, free: true));
            Assert.Equal(remaining, player.Library.Length);
            Assert.Equal(14, player.TopCard);
            Assert.DoesNotContain(14, player.Hand);
            var bottom = player.Library[..6].ToArray();
            Assert.Equal(Enumerable.Range(8, 6).ToArray(), bottom.Order().ToArray());
            return bottom;
        }

        int[] first = Bottom(1);
        Assert.Equal(first, Bottom(1));
        Assert.Contains(Enumerable.Range(2, 5), seed => !first.SequenceEqual(Bottom(seed)));
    }

    [Fact]
    public void Profile_SpellResolutionOnPermanent_RejectsDefinition()
    {
        var rules = LocalLookup();
        Assert.Throws<InvalidDataException>(() => Printed(rules, local: true, type: "Artifact"));
    }

    private static GoldfishCardRules Disabled(string name) => LocalRules($$"""{"card":"{{name}}","enabled":false}""");

    private static GoldfishCard Printed(GoldfishCardRules rules, bool local = false, string type = "Instant")
    {
        var source = local ? Card(Local, type, LocalLine, "{2}{U}", 3) : Card(Vision, "Instant // Land", "", "{2}{U}", 3) with
        {
            Layout = "modal_dfc",
            ProducedMana = ["U"],
            CardFaces =
            [
                new ScryfallFaceData { Name = "Silundi Vision", TypeLine = "Instant", ManaCost = "{2}{U}", OracleText = Line },
                new ScryfallFaceData { Name = "Silundi Isle", TypeLine = "Land", OracleText = "This land enters tapped.\n{T}: Add {U}." },
            ],
        };
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = source, Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        return Assert.Single(deck.Library, card => card.Name == source.Name);
    }

    private static bool CastPaid(GoldfishPlayer player)
    {
        player.Mana.Float(new Mana(ManaColor.Blue, 3));
        Assert.True(player.Mana.Pay(player.Card(1).CastingCost));
        return player.Cast(1);
    }

    private static GoldfishPlayer Player(GoldfishCardRules rules, GoldfishCard spell, GoldfishCard[] top, int seed = 1)
    {
        var deck = Deck([Blank], [spell, Blank, Blank, Blank, Blank, Blank, Blank, .. top]) with { CardRules = rules };
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        var player = new GoldfishGame(deck, null, seed, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        return player;
    }

    private static void OnTable(GoldfishDeck deck, GoldfishDeck rival, bool stack, Action<GoldfishPlayer, GoldfishPlayer> check,
        GoldfishStackPilot? pilot = null)
    {
        var game = new TableGame([deck, rival, Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? pilot ?? new GoldfishStackPilot { UseCardModels = true } : null);
        bool checkedCast = false;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                check(active.Player, game.Seats[1].Player);
                checkedCast = true;
            }
        });
        Assert.True(checkedCast);
    }
}
