using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks once-per-turn source power mana and own-turn or opposing-turn spell counts.</summary>
public sealed class GoldfishViviStellaTests
{
    private const string Mage = "Vivi Ornitier";
    private const string Copyist = "Stella Lee, Wild Card";
    private const string PowerMana = "{0}: Add X mana in any combination of {U} and/or {R}, where X is Vivi Ornitier's power. Activate only during your turn and only once each turn.";
    private const string Grow = "Whenever you cast a noncreature spell, put a +1/+1 counter on Vivi Ornitier and it deals 1 damage to each opponent.";
    private const string Exile = "Whenever you cast your second spell each turn, exile the top card of your library. Until the end of your next turn, you may play that card.";
    private const string Copy = "{T}: Copy target instant or sorcery spell you control. You may choose new targets for the copy. Activate only if you've cast three or more spells this turn.";

    [Fact]
    public void PlanRituals_SoloPowerMana_OneActivationEvenAcrossForecastPayments()
    {
        var ritual = Spell("Blue ritual", 1) with
        {
            Types = CardType.Instant,
            CastingCost = GoldfishCostParser.Parse("{U}"),
            Ritual = new GoldfishRitual(ManaColor.Red, 3, null, false, false, false),
        };
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        var deck = Deck([Blank], [Printed(Mage), ritual]);
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        player.StartOwnTurn();
        Assert.True(player.Hand.Remove(1));
        player.Resolve(1);
        var source = Assert.Single(player.Board);
        GoldfishEffects.AddPowerCounters(player, source, 2);
        Assert.Null(player.Mana.PlanRituals(new Cost { Generic = 5 }));
        Assert.Equal(2, player.Mana.Available);
        Assert.Equal(2, Assert.Single(player.Mana.PlanRituals(new Cost { Generic = 4 })!));
        Assert.Equal(2, player.Mana.Available);
        Assert.True(player.Mana.Pay(player.CostToPay(2, out int tax), tax));
        Assert.Equal(1, player.Mana.Available);
        Assert.True(player.Cast(2));
        Assert.Equal(3, source.PowerCounters);
        Assert.True(player.Mana.Pay(new Cost { Generic = 4 }));
        Assert.Equal(0, player.Mana.Available);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Pay_SourcePower_UsesCurrentPowerOnceAndOnlyOnYourTurn(bool stack, bool local)
    {
        var card = local ? RenamedMage() : Printed(Mage);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        GoldfishPlayer? owner = null;
        bool checkedReset = false;
        Run(card, pilot, (game, seat) =>
        {
            string pair = local ? "{B}{G}" : "{U}{R}";
            if (game.Turn == 1)
            {
                var p = seat.Player;
                owner = p;
                var mage = Assert.Single(p.Board);
                Assert.Equal(0, p.Mana.Available);
                Assert.True(p.Cast(2, free: true));
                Assert.True(p.Cast(3, free: true));
                Assert.Equal(2, mage.PowerCounters);
                Assert.All(game.Seats.Skip(1), other => Assert.Equal(38, other.Life));
                mage.Tapped = true;
                Assert.Equal(2, p.Mana.Available);
                Assert.True(p.Mana.Pay(new Cost { Generic = 1 }, spend: false,
                    reserve: new Cost { Generic = 1 }, persistentReserve: false));
                Assert.True(p.Mana.Pay(GoldfishCostParser.Parse(pair), spend: false));
                Assert.False(p.Mana.Pay(GoldfishCostParser.Parse("{3}")));
                Assert.False(p.Mana.Pay(GoldfishCostParser.Parse("{C}")));
                Assert.False(p.Mana.Pay(GoldfishCostParser.Parse(pair), reserve: GoldfishCostParser.Parse("{1}")));
                Assert.True(p.Mana.Pay(GoldfishCostParser.Parse(pair)));
                Assert.Equal(0, p.Mana.Available);
                Assert.Equal(0, pilot?.Depth ?? 0);
                GoldfishEffects.AddPowerCounters(p, mage, 1);
                p.Policy.Activate();
                Assert.Equal(0, p.Mana.Available);
                Assert.False(p.Mana.Pay(GoldfishCostParser.Parse("{1}")));
            }
            else if (game.Turn == 2)
            {
                Assert.Equal(0, owner!.Mana.Available);
            }
            else if (game.Turn == 5)
            {
                Assert.Equal(3, seat.Player.Mana.Available);
                Assert.True(seat.Player.Mana.Pay(GoldfishCostParser.Parse(pair)));
                Assert.False(seat.Player.Board[0].Tapped);
                Assert.Equal(1, seat.Player.Mana.Available);
                Assert.True(seat.Player.Mana.Pay(GoldfishCostParser.Parse("{1}")));
                Assert.Equal(0, seat.Player.Mana.Available);
                checkedReset = true;
            }
        });
        Assert.True(checkedReset);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pay_OnceOnlyMana_CanConvokeSeparatelyWithoutDoubleSpending(bool stack)
    {
        Run(Printed(Mage), stack ? new GoldfishStackPilot { UseCardModels = true } : null, (game, seat) =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var p = seat.Player;
            var mage = Assert.Single(p.Board);
            GoldfishEffects.AddPowerCounters(p, mage, 2);
            Assert.False(p.Mana.Pay(GoldfishCostParser.Parse("{4}"), convoke: true));
            Assert.False(mage.Tapped);
            Assert.True(p.Mana.Pay(GoldfishCostParser.Parse("{3}"), convoke: true));
            Assert.True(mage.Tapped);
            Assert.Equal(0, p.Mana.Available);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_DisabledRules_GrantNoManaExileOrCopy(bool mage)
    {
        string name = mage ? Mage : Copyist;
        var rules = LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        var source = Printed(name, rules);
        Run(source, new GoldfishStackPilot { UseCardModels = true }, (game, seat) =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var p = seat.Player;
            var card = p.Board[0];
            card.TemporaryHaste = true;
            GoldfishEffects.AddPowerCounters(p, card, 2);
            Assert.True(p.Cast(2, free: true));
            Assert.True(p.Cast(3, free: true));
            int before = p.Library.Length;
            Assert.True(p.Cast(4, free: true));
            p.Policy.Activate();
            Assert.False(card.Tapped);
            Assert.Empty(p.PlayableExile);
            Assert.Equal(0, p.Mana.Available);
            Assert.Equal(2, card.PowerCounters);
            Assert.Equal(1, before - p.Library.Length);
            Assert.All(game.Seats.Skip(1), other => Assert.Equal(40, other.Life));
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Cast_SecondSpellExilesThroughNextTurn_ThirdEnablesATargetedCopy(bool stack, bool local)
    {
        var source = local ? RenamedCopyist() : Printed(Copyist);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        GoldfishPlayer? owner = null;
        bool checkedExpiration = false;
        Run(source, pilot, (game, seat) =>
        {
            if (game.Turn == 1)
            {
                var p = seat.Player;
                owner = p;
                var creature = p.Board[0];
                creature.TemporaryHaste = true;
                Assert.True(p.Cast(2, free: true));
                Assert.Empty(p.PlayableExile);
                Assert.True(p.Cast(3, free: true));
                Assert.False(creature.Tapped);
                Assert.Equal(8, Assert.Single(p.PlayableExile));
                int before = p.Library.Length;
                Assert.True(p.Cast(4, free: true));
                Assert.True(creature.Tapped);
                Assert.Equal(2, before - p.Library.Length);
                Assert.Equal(3, p.SpellsCastThisTurn);
                p.Remove(creature);
            }
            else if (game.Turn is 2 or 5)
            {
                Assert.Equal(8, Assert.Single(owner!.PlayableExile));
            }
            else if (game.Turn == 6)
            {
                Assert.Empty(owner!.PlayableExile);
                checkedExpiration = true;
            }
        });
        Assert.True(checkedExpiration);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_SecondInstantWithAdditionalTriggers_ExilesTwoCardsWithoutCountingAnotherCast(bool stack)
    {
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        Run(Printed(Copyist), pilot, (game, seat) =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Assert.True(player.Hand.Remove(5));
            player.Resolve(5);
            pilot?.FinishModelAction();
            Assert.True(player.Cast(2, free: true));
            Assert.True(player.Cast(3, free: true));
            Assert.Equal(2, player.SpellsCastThisTurn);
            Assert.Equal(new[] { 8, 9 }, player.PlayableExile.OrderBy(id => id));
        }, modifier: GoldfishMagecraftEngineTests.ReadDuality());
    }

    [Fact]
    public void Activate_TargetCounteredBeforeCopyResolves_TapCostIsSpentAndNoCopyIsMade()
    {
        // The two preceding spells have frame IDs 1 and 2. The exile trigger has ID 3.
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 4, RootId: 4)) { UseCardModels = true, RecordTrace = true };
        Run(Printed(Copyist), pilot, (game, seat) =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var p = seat.Player;
            var creature = p.Board[0];
            creature.TemporaryHaste = true;
            Assert.True(p.Cast(2, free: true));
            Assert.True(p.Cast(3, free: true));
            game.Seats[1].Player.Mana.Float(new Mana(ManaColor.Blue, 2));
            int before = p.Library.Length;
            Assert.False(p.Cast(4, free: true));
            Assert.Equal(StackOutcome.Countered, pilot.RootOutcome);
            Assert.True(creature.Tapped);
            Assert.Equal(before, p.Library.Length);
        });
    }

    [Fact]
    public void Activate_CopySourceLeavesAfterTap_AbilityStillCopiesSpell()
    {
        GoldfishPlayer? armed = null;
        bool removed = false;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (!removed && armed is not null && armed.Board[0].Tapped)
                {
                    removed = true;
                    armed.Remove(armed.Board[0]);
                }
            },
        };
        Run(Printed(Copyist), pilot, (game, seat) =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var p = seat.Player;
            p.Board[0].TemporaryHaste = true;
            Assert.True(p.Cast(2, free: true));
            Assert.True(p.Cast(3, free: true));
            int before = p.Library.Length;
            armed = p;
            Assert.True(p.Cast(4, free: true));
            armed = null;
            Assert.True(removed);
            Assert.Equal(2, before - p.Library.Length);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_SummoningSickSource_DoesNotCopy(bool stack)
    {
        Run(Printed(Copyist), stack ? new GoldfishStackPilot { UseCardModels = true } : null, (game, seat) =>
        {
            if (game.Turn == 1)
            {
                var p = seat.Player;
                Assert.True(p.Cast(2, free: true));
                Assert.True(p.Cast(3, free: true));
                int before = p.Library.Length;
                Assert.True(p.Cast(4, free: true));
                Assert.Equal(1, before - p.Library.Length);
                Assert.False(p.Board[0].Tapped);
            }
        });
    }

    [Fact]
    public void Read_ChangedColorOrSpellThreshold_RejectsLocalRule()
    {
        Assert.Throws<InvalidDataException>(() => RenamedMage(invalid: true));
        Assert.Throws<InvalidDataException>(() => RenamedCopyist(invalid: true));
    }

    private static GoldfishCard RenamedMage(bool invalid = false)
    {
        string mana = PowerMana.Replace(Mage, "Scholar").Replace("{U}", "{B}").Replace("{R}", "{G}");
        string growth = Grow.Replace(Mage, "Scholar");
        var rules = LocalRules($$"""
            {"card":"Scholar","note":"Make mana equal to power.","abilities":[
              {"line":"{{mana}}","requires":"creature","when":"manaAbility","kind":"powerMana","cost":"{0}",
               "colors":["black","{{(invalid ? "white" : "green")}}"],"limit":1,"during":"yourTurn"},
              {"line":"{{growth}}","requires":"creature","when":"noncreatureCast","kind":"addSourceCounters",
               "counter":"power","count":1,"damageEachOpponent":1}
            ]}
            """);
        return Read("Scholar", mana + "\n" + growth, rules);
    }

    private static GoldfishCard RenamedCopyist(bool invalid = false)
    {
        var rules = LocalRules($$"""
            {"card":"Copy artist","note":"Copy a spell after three casts.","abilities":[
              {"line":"{{Exile}}","requires":"creature","when":"yourSecondSpell","kind":"playExiledTop",
               "count":1,"until":"endOfYourNextTurn"},
              {"line":"{{Copy}}","requires":"creature","when":"activation","kind":"copyControlledSpell",
               "tap":true,"minimumCasts":{{(invalid ? 2 : 3)}},"pick":"lastInstantOrSorcery"}
            ]}
            """);
        return Read("Copy artist", Exile + "\n" + Copy, rules);
    }

    [Theory]
    [InlineData(Mage)]
    [InlineData(Copyist)]
    public void Create_RestrictedStack_RejectsSpellCountAndPowerMana(string name)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Printed(name)]);
        var error = Assert.Throws<NotSupportedException>(() => new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true }, stackPilot: new GoldfishStackPilot()));
        Assert.Contains(name, error.Message);
    }

    private static GoldfishCard Printed(string name, GoldfishCardRules? rules = null) =>
        Read(name, name == Mage ? PowerMana + "\n" + Grow : Exile + "\n" + Copy, rules ?? GoldfishCardRules.Default);

    private static GoldfishCard Read(string name, string text, GoldfishCardRules rules)
    {
        bool mana = name is Mage or "Scholar";
        var data = Card(name, "Legendary Creature — Human Wizard", text, "{1}{U}{R}", 3) with
        {
            Power = mana ? "0" : "2",
            Toughness = mana ? "3" : "4",
        };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = data, Quantity = 1 }], rules);
        return Assert.Single(library);
    }

    private static void Run(GoldfishCard source, GoldfishStackPilot? pilot, Action<TableGame, TableGame.Seat> test,
        GoldfishCard? modifier = null)
    {
        var spell = Spell("Spell", 0) with { Types = CardType.Instant };
        var draw = spell with { Name = "Cantrip", Effects = [new Effect(EffectKind.Draw, Trigger.Resolution, 1)] };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [source, spell, spell, draw, modifier ?? Blank, Blank, Blank, Land, Land]);
        decks[1] = Deck([Blank], [TableAnswerTestDecks.Interaction("Counter target spell.")]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                Assert.True(seat.Player.Hand.Remove(1));
                seat.Player.Resolve(1);
                pilot?.FinishModelAction();
                ran = true;
            }
            test(game, seat);
        });
        Assert.True(ran);
        Assert.Null(pilot?.StopReason);
    }
}
