using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Scripted casting-cost reductions and their payment paths.</summary>
public sealed class GoldfishStageCTests
{
    /// <summary>Reducers stack and affect payment without changing printed mana value.</summary>
    [Fact]
    public void TwoOffCastsFiveGenericWithThreeManaAndLeavesPrintedValue()
    {
        GoldfishCard spell = Body("Five", 3, 5);
        GoldfishPlayer player = Solo(Deck([Reducer(1), Reducer(1)], [spell]));
        player.Resolve(0);
        player.Resolve(1);
        player.Hand.Clear();
        player.Hand.Add(2);
        player.Mana.Float(new Mana(ManaColor.White, 3));

        Assert.Equal(3, player.CostToPay(2, out int tax).Generic + tax);
        Assert.False(TableCounterspell.Matches(Interaction("Counter target spell with mana value 3 or less."), player.Card(2)));
        Assert.True(TableCounterspell.Matches(Interaction("Counter target spell with mana value 5 or less."), player.Card(2)));
        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
        Assert.DoesNotContain(2, player.Hand);
        Assert.Equal(0, player.Mana.Available);
    }

    /// <summary>Tax is added before reduction and colored symbols still require payment.</summary>
    [Fact]
    public void ReducesCommanderTaxWithoutRemovingColoredMana()
    {
        GoldfishCard commander = Body("Blue commander", 1, 0) with
        {
            ManaValue = 1,
            CastingCost = new Cost { Symbols = [new Symbol(ManaColor.Blue)] },
        };
        GoldfishPlayer player = Solo(Deck([commander], [Reducer(3)]));
        player.Resolve(1);
        Assert.True(player.Cast(0, free: true));
        player.Remove(Assert.Single(player.Board, source => source.Id == 0));

        Cost cost = player.CostToPay(0, out int tax);
        Assert.Equal(0, cost.Generic + tax);
        Assert.Equal(new Symbol(ManaColor.Blue), Assert.Single(cost.Symbols));
        player.Mana.Float(new Mana(ManaColor.White, 1));
        Assert.False(player.Mana.Pay(cost, tax, spend: false));
        player.Mana.Float(new Mana(ManaColor.Blue, 1));
        Assert.True(player.Mana.Pay(cost, tax, spend: false));
    }

    /// <summary>Each filter matches only its intended card types, including multiple types.</summary>
    [Theory]
    [InlineData("all", 1, 1, 1, 1, 1)]
    [InlineData("creature", 1, 2, 2, 2, 1)]
    [InlineData("noncreature", 2, 1, 1, 1, 2)]
    [InlineData("artifact", 2, 2, 2, 1, 1)]
    [InlineData("instant", 2, 1, 2, 2, 2)]
    [InlineData("sorcery", 2, 2, 1, 2, 2)]
    public void FiltersSpells(string filter, int creature, int instant, int sorcery, int artifact, int artifactCreature)
    {
        var readings = GoldfishReadingReader.Read(Reading(filter));
        Assert.Empty(readings.Errors);
        var reading = Assert.Single(readings.Readings);
        Effect effect = Assert.Single(reading.Effects);
        Assert.Equal(GoldfishApproximationAccuracy.Status.Unchecked, GoldfishApproximationAccuracy.Classify(effect.Kind, effect.Trigger));

        GoldfishPlayer player = Solo(Deck([Reducer(1) with { Effects = [effect] }],
            [Body("Creature", 1, 2), Spell("Instant", 2) with { Types = CardType.Instant },
                Spell("Sorcery", 2) with { Types = CardType.Sorcery },
                Spell("Artifact", 2) with { Types = CardType.Artifact },
                Body("Artifact creature", 1, 2) with { Types = CardType.Creature | CardType.Artifact }]));
        player.Resolve(0);
        Assert.Equal(new[] { creature, instant, sorcery, artifact, artifactCreature },
            Enumerable.Range(1, 5).Select(id => player.CostToPay(id, out _).Generic));
    }

    /// <summary>Reducers require an approximate, continuous reading with a fixed whole amount and a known filter.</summary>
    [Theory]
    [InlineData("approximate", "resolution", "all", "1", "")]
    [InlineData("effects", "continuous", "all", "1", "")]
    [InlineData("approximate", "continuous", "land", "1", "")]
    [InlineData("approximate", "continuous", "all", "1.5", "")]
    [InlineData("approximate", "continuous", "all", "1", """, "chance": 1""")]
    [InlineData("approximate", "continuous", "all", "1", """, "input": "lands", "perInput": 1""")]
    public void RejectsUnsupportedReadings(string outcome, string trigger, string filter, string amount, string extra)
    {
        Assert.NotEmpty(GoldfishReadingReader.Read(Reading(filter, outcome, trigger, amount, extra)).Errors);
    }

    /// <summary>A reducer only applies while it is on the battlefield and active.</summary>
    [Fact]
    public void ReducerCannotDiscountItsOwnCastAndStopsAfterRemoval()
    {
        GoldfishCard reducer = Reducer(2) with
        {
            Effects = [new Effect(EffectKind.SpellsCostLess, Trigger.Continuous, 2) { MinimumCharge = 1 }],
        };
        GoldfishPlayer player = Solo(Deck([reducer], [Spell("Five", 5)]));
        Assert.Same(reducer.CastingCost, player.CostToPay(0, out _));
        player.Resolve(0);
        GoldfishPlayer.Permanent source = Assert.Single(player.Board);
        Assert.Equal(5, player.CostToPay(1, out _).Generic);
        source.Charge = 1;
        Assert.Equal(3, player.CostToPay(1, out _).Generic);
        player.Remove(source);
        Assert.Equal(5, player.CostToPay(1, out _).Generic);
    }

    /// <summary>A table counterspell and instant removal each pay only their colored symbol with a reducer.</summary>
    [Fact]
    public void TableAnswersPayReducedCosts()
    {
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Body("Threat", 8, 5)], []);
        decks[2] = Deck([Reducer(2)], [Interaction("Counter target spell.", cost: "{2}{U}"), Island,
            Interaction("Destroy target creature.", cost: "{2}{U}")]);
        TableGame game = Game(decks);
        bool answered = false;
        game.Run(default, seat =>
        {
            if (game.Round != 4)
            {
                return;
            }

            if (seat.Position == 2)
            {
                seat.Player.Resolve(0);
                Prepare(seat, 1, 2);
            }

            if (seat.Position == 0)
            {
                var target = TableTestDecks.AddCreature(seat, Body("Target", 6, 0));
                Assert.False(seat.Player.Cast(0));
                Assert.Equal(1, seat.SpellsCountered);
                var responder = game.Seats[2];
                Assert.True(responder.Player.Board.Single(source => source.Id == 2).Tapped);
                responder.Player.Hand.Add(3);
                responder.Player.Mana.Float(new Mana(ManaColor.Blue, 1));
                Assert.True(TableGame.TryInstantRemoval(responder, seat, target));
                Assert.True(target.Removed);
                Assert.Equal(0, responder.Player.Mana.Available);
                answered = true;
            }
        });

        Assert.True(answered);
    }

    /// <summary>The combo planner and table payment use the same reduced piece cost.</summary>
    [Fact]
    public void TableComboPiecePaysReducedCost()
    {
        GoldfishCard first = Spell("First", 3) with { IsPermanent = true, Types = CardType.Artifact };
        GoldfishCard last = Spell("Last", 0) with { IsPermanent = true, Types = CardType.Artifact };
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[2] = Deck([Reducer(2)], [first, last, Island], new GoldfishCombo([first.Name, last.Name]));
        TableGame game = Game(decks);
        bool cast = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            seat.Player.Resolve(0);
            var land = Prepare(seat, 1, 3);
            seat.Player.Hand.Add(2);
            Assert.Equal(GoldfishCastResult.Progress, seat.Player.Policy.CastNext());
            Assert.True(land.Tapped);
            Assert.Empty(seat.Player.Hand);
            Assert.Equal(TableLossCause.Combo, game.WinCause);
            cast = true;
        });

        Assert.True(cast);
    }

    /// <summary>Starts a solo player using the stage-C fixtures.</summary>
    private static GoldfishPlayer Solo(GoldfishDeck deck)
    {
        var game = new GoldfishGame(deck, null, 1, 0, null, new GoldfishScript { KeepOpeningHand = true });
        GoldfishPlayer player = game.Player!;
        player.Open();
        return player;
    }

    /// <summary>Creates a permanent with the desired spell cost reduction.</summary>
    private static GoldfishCard Reducer(int amount) => Spell("Reducer", 3) with
    {
        IsPermanent = true,
        Types = CardType.Artifact,
        Effects = [new Effect(EffectKind.SpellsCostLess, Trigger.Continuous, amount)],
    };

    /// <summary>Constructs a reading that supplies the selected reducer effect.</summary>
    private static string Reading(string filter, string outcome = "approximate", string trigger = "continuous",
        string amount = "1", string extra = "") => $$"""
        [{"card":"Reducer","line":"Reduce costs.","outcome":"{{outcome}}","reason":"Estimated discount.",
          "effects":[{"kind":"spellsCostLess","trigger":"{{trigger}}","spells":"{{filter}}","amount":{{amount}}{{extra}}}]}]
        """;
}
