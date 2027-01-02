using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishOptionalPaymentTests
{
    private const string Parent = "Starscape Cleric";
    private const string Offspring = "Offspring {2}{B}";
    private const string Reminder = " (You may pay an additional {2}{B} as you cast this spell. If you do, when this creature enters, create a 1/1 token copy of it.)";
    private const string Drain = "\nFlying\nThis creature can't block.\nWhenever you gain life, each opponent loses 1 life.";
    private const string Source = "K'rrik, Son of Yawgmoth";
    private const string Life = "For each {B} in a cost, you may pay 2 life rather than pay that mana.";

    [Theory]
    [InlineData(Parent, Offspring)]
    [InlineData(Source, Life)]
    public void Profile_OnlyBindsPrintedCostToDeclaredCreature(string name, string line)
    {
        var disabled = LocalRules(JsonSerializer.Serialize(new { card = name, enabled = false }));
        Assert.Single(Read(name, line).Effects);
        Assert.Empty(Read(name, line, disabled).Effects);
        Assert.Empty(Read(name, line.Replace("{B}", "{R}")).Effects);
        Assert.Empty(Read(name, line + " (Unrelated text.)").Effects);
        Assert.Empty(Read(name, line, type: "Enchantment").Effects);
        Assert.Empty(Read("Alias", line).Effects);
    }

    [Fact]
    public void Profile_ActualCards_PreservesOtherPrintedAbilities()
    {
        var parent = Read(Parent, Offspring + Reminder + Drain);
        Assert.Contains(parent.Effects, e => e.Trigger == Trigger.LifeGained);
        Assert.False(parent.Lines[0].NeedsReading);
        var source = Read(Source, "({B/P} can be paid with either {B} or 2 life.)\nLifelink\n" + Life
            + "\nWhenever you cast a black spell, put a +1/+1 counter on K'rrik.", cost: "{4}{B/P}{B/P}{B/P}");
        Assert.Contains(source.Effects, e => e.Kind == EffectKind.Lifelink);
        Assert.False(Assert.Single(source.Lines, line => line.Text == Life).NeedsReading);
        Assert.True(source.Lines[^1].NeedsReading);
        Assert.Equal(6, source.CastingCost.Life);
    }

    [Fact]
    public void LocalRule_MismatchedPrintedParameters_AreRejected()
    {
        Assert.Throws<InvalidDataException>(() => Rules("First", new
        {
            line = Offspring,
            requires = "creature",
            when = "cast",
            kind = "offspring",
            cost = "{2}{U}",
        }));
        Assert.Throws<InvalidDataException>(() => Rules("Second", new
        {
            line = Life,
            requires = "creature",
            when = "continuous",
            kind = "lifeForMana",
            color = "red",
            life = 2,
        }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CastNext_OffspringPaidBeforePriority_CopiedOnlyOnEntry(bool stack, bool enough)
    {
        var card = Read(Parent, Offspring + Reminder + Drain);
        int availableAtPriority = -1;
        Run(stack, [card], (game, active, pilot) =>
        {
            var p = active.Player;
            p.Mana.Float(new Mana(ManaColor.Black, enough ? 5 : 4));
            Assert.Equal(GoldfishCastResult.Progress, p.Policy.CastNext());
            Assert.Equal(enough ? 0 : 2, p.Mana.Available);
            if (stack)
            {
                Assert.Equal(enough ? 0 : 2, availableAtPriority);
            }
            Assert.Equal(enough ? 2 : 1, p.Board.Count);
            if (enough)
            {
                var token = Assert.Single(p.Board, c => c.Id < 0);
                Assert.Equal(1, GoldfishEffects.Power(p, token));
                Assert.Equal(1, GoldfishEffects.Toughness(p, token));
                Assert.True(token.Card.HasFlying);
            }
            Act(pilot, () => p.GainLife(1));
            Assert.Equal(enough ? 38 : 39, game.Seats[1].Life);
        }, respond: (active, _) =>
        {
            if (availableAtPriority < 0)
            {
                availableAtPriority = active.Player.Mana.Available;
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_CounteredParent_StillPaysAdditionalCost(bool stack)
    {
        Run(stack, [Read(Parent, Offspring) with { ManaValue = 5 }], (game, active, _) =>
        {
            var defender = game.Seats[3].Player;
            int hand = defender.Hand.Count;
            defender.Mana.Float(new Mana(ManaColor.Blue, 1));
            active.Player.Mana.Float(new Mana(ManaColor.Black, 3));
            Assert.False(active.Player.Cast(1, free: true));
            Assert.Equal(hand - 1, defender.Hand.Count);
            Assert.Equal(0, active.Player.Mana.Available);
            Assert.Empty(active.Player.Board);
        }, counter: true);
    }

    [Fact]
    public void Cast_ParentLeavesAfterEntry_OffspringTriggerStillCreatesOneToken()
    {
        bool removed = false;
        Run(true, [Read(Parent, Offspring)], (_, owner, _) =>
        {
            owner.Player.Mana.Float(new Mana(ManaColor.Black, 3));
            owner.Player.Cast(1, free: true);

            Assert.True(removed);
            var token = Assert.Single(owner.Player.Board);
            Assert.True(token.Id < 0);
            Assert.Equal(1, GoldfishEffects.Power(owner.Player, token));
            Assert.Equal(0, owner.Player.Mana.Available);
        }, respond: (owner, _) =>
        {
            if (!removed && owner.Player.Board.Find(piece => piece.Id == 1) is { } parent)
            {
                removed = true;
                owner.Player.RemoveFromBoard(parent);
            }
        });
    }

    [Fact]
    public void Resolve_PutOntoBattlefieldWithoutCasting_CannotPayOffspring()
    {
        Run(false, [Read(Parent, Offspring)], (_, active, _) =>
        {
            active.Player.Mana.Float(new Mana(ManaColor.Black, 3));
            Assert.True(active.Player.Hand.Remove(1));
            active.Player.Resolve(1);
            Assert.Equal(3, active.Player.Mana.Available);
            Assert.Single(active.Player.Board);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_FreeAlias_CanPayPrintedOffspringCost(bool stack)
    {
        var rules = Rules("Parent", new
        {
            line = "Offspring {U}",
            requires = "creature",
            when = "cast",
            kind = "offspring",
            cost = "{U}",
        });
        Run(stack, [Read("Parent", "Offspring {U}", rules)], (_, active, _) =>
        {
            active.Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(0, active.Player.Mana.Available);
            Assert.Equal(2, active.Player.Board.Count);
        }, rules);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_MixedBlackManaAndLife_RespectsAvailableLife(bool stack)
    {
        bool observed = false;
        Run(stack, [Read(Source, Life), Read("Body", "", cost: "{B}{B}")], (_, active, _) =>
        {
            var p = active.Player;
            DeploySource(p);
            active.Life = 3;
            p.Mana.Float(new Mana(ManaColor.Black, 1));
            Assert.Equal(GoldfishCastResult.Progress, p.Policy.CastNext());
            Assert.Equal(1, active.Life);
            Assert.Equal(0, p.Mana.Available);
            Assert.Contains(p.Board, permanent => permanent.Id == 2);
            Assert.Equal(stack, observed);
        }, respond: (active, _) =>
        {
            observed = true;
            Assert.Equal(1, active.Life);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Pay_OptionalLife_RejectsLethalOrProtectedPaymentAndAllowsNormalMana(bool stack, bool protect)
    {
        Run(stack, [Read(Source, Life)], (_, active, pilot) =>
        {
            var p = active.Player;
            DeploySource(p);
            var cost = GoldfishCostParser.Parse("{B}");
            active.Life = protect ? 20 : 2;
            active.ProtectedUntilUntap = protect;
            Assert.False(p.Mana.Pay(cost, spend: false));
            p.Mana.Float(new Mana(ManaColor.Black, 1));
            Act(pilot, () => Assert.True(p.Mana.Pay(cost)));
            Assert.Equal(protect ? 20 : 2, active.Life);
            Assert.Equal(0, p.Mana.Available);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pay_AliasSupportsOnlyEligiblePipsAndRespectsCostBudget(bool stack)
    {
        var rules = Rules("Source", new
        {
            line = Life.Replace("{B}", "{R}"),
            requires = "creature",
            when = "continuous",
            kind = "lifeForMana",
            color = "red",
            life = 2,
        });
        Run(stack, [Read("Source", Life.Replace("{B}", "{R}"), rules)], (_, active, pilot) =>
        {
            var p = active.Player;
            var source = DeploySource(p);
            var cost = GoldfishCostParser.Parse("{R}");
            Assert.False(p.Mana.Pay(GoldfishCostParser.Parse("{B}"), spend: false));
            Assert.False(p.Mana.Pay(GoldfishCostParser.Parse("{R/U}"), spend: false));
            Assert.False(p.Mana.Pay(GoldfishCostParser.Parse("{2/R}"), spend: false));
            Assert.False(p.Mana.Pay(GoldfishCostParser.Parse("{1}"), spend: false));
            Assert.False(p.Mana.Pay(cost, spend: false, effectLife: 38));
            Assert.True(p.Mana.Pay(cost, spend: false));
            Assert.Equal(40, active.Life);
            Act(pilot, () => Assert.True(p.Mana.Pay(cost)));
            Assert.Equal(38, active.Life);
            p.RemoveFromBoard(source);
            Assert.False(p.Mana.Pay(cost, spend: false));
        }, rules);
    }

    [Theory]
    [InlineData(false, 5, true)]
    [InlineData(true, 5, true)]
    [InlineData(false, 4, false)]
    [InlineData(true, 4, false)]
    public void ResolveComboPieces_TwoBlackPipsShareLifeBudget(bool stack, int life, bool payable)
    {
        Run(stack, [Read(Source, Life), Read("First", "", cost: "{B}"), Read("Last", "", cost: "{B}")],
            (_, active, _) =>
            {
                var player = active.Player;
                DeploySource(player);
                active.Life = life;
                Assert.Equal(payable, player.Driver.ResolveComboPieces([2, 3], null, []));
                Assert.Equal(payable ? 1 : life, active.Life);
                Assert.Equal(payable ? 3 : 1, player.Board.Count);
                Assert.Equal(payable ? 0 : 2, player.Hand.Count);
            });
    }

    [Theory]
    [InlineData(false, 4, true)]
    [InlineData(true, 4, true)]
    [InlineData(false, 3, false)]
    [InlineData(true, 3, false)]
    public void Activate_HeldAnswerReservesLifeAfterDrawWithoutPrepaying(bool stack, int life, bool canDraw)
    {
        var draw = Read("Doctor Doom, Unrivaled",
            "Lifelink\n{T}: You draw a card and lose 1 life. Then if your library has no cards in it, you win the game.");
        var answer = Read("Answer", "Counter target spell.", type: "Instant", cost: "{B}");
        Run(stack, [Read(Source, Life), draw, answer], (_, active, _) =>
        {
            var player = active.Player;
            DeploySource(player);
            Assert.True(player.Hand.Remove(2));
            player.Resolve(2);
            var source = player.Board.Single(piece => piece.Id == 2);
            source.TemporaryHaste = true;
            active.Life = life;
            active.OwnTurns = 4;
            Assert.NotNull(player.Policy.TableReserve());

            player.Policy.Activate();

            Assert.Equal(canDraw, source.Tapped);
            Assert.Equal(canDraw ? 2 : 1, player.Hand.Count);
            Assert.Equal(canDraw ? life - 1 : life, active.Life);
            Assert.NotNull(player.Policy.TableReserve());
        });
    }

    [Fact]
    public void Pay_ManaNowAndLifeLater_ReserveDoesNotSpendTwice()
    {
        Run(false, [Read(Source, Life)], (_, active, _) =>
        {
            var player = active.Player;
            var source = DeploySource(player);
            active.Life = 3;
            var pip = GoldfishCostParser.Parse("{B}");
            player.Mana.Float(new Mana(ManaColor.Black, 1));
            Assert.False(player.Mana.Pay(pip, reserve: pip, effectLife: 1));
            Assert.False(player.Mana.Pay(pip, reserve: pip, reserved: new(null, KeepInPlay: source, LeavesAfterPayment: true)));
            Assert.True(player.Mana.Pay(pip, reserve: pip, spend: false));
            Assert.Equal(3, active.Life);
            Assert.Equal(1, player.Mana.Available);
            Assert.True(player.Mana.Pay(pip, reserve: pip));
            Assert.Equal(3, active.Life);
            Assert.Equal(0, player.Mana.Available);
            Assert.True(player.Mana.Pay(pip));
            Assert.Equal(1, active.Life);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PayForSpell_TargetTapsButStaysInPlay_StillGrantsLifePaymentForReserve(bool stack)
    {
        var grant = Read(Source, Life) with { HasHaste = true, PermanentMana = new Mana(ManaColor.Red, 1) };
        Run(stack, [grant], (_, active, _) =>
        {
            var player = active.Player;
            var source = DeploySource(player);
            var pip = GoldfishCostParser.Parse("{B}");
            var cost = GoldfishCostParser.Parse("{R}");
            active.Life = 3;

            Assert.True(player.Mana.PayForSpell(Blank, source, cost, 0, reserve: pip));
            Assert.True(source.Tapped);
            Assert.Equal(3, active.Life);
            Assert.True(player.Mana.Pay(pip));
            Assert.Equal(1, active.Life);
        });
    }

    private static GoldfishPlayer.Permanent DeploySource(GoldfishPlayer player)
    {
        Assert.True(player.Hand.Remove(1));
        player.Resolve(1);
        return Assert.Single(player.Board);
    }

    private static GoldfishCardRules Rules(string name, params object[] abilities) =>
        LocalRules(JsonSerializer.Serialize(new { card = name, note = "Fixture.", abilities }));

    private static GoldfishCard Read(string name, string text, GoldfishCardRules? rules = null,
        string type = "Creature", string cost = "{1}{B}")
    {
        var card = Card(name, type, text, cost, 2) with { Power = "2", Toughness = "3" };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = card, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default);
        return Assert.Single(library);
    }

    private static void Act(GoldfishStackPilot? pilot, Action action)
    {
        if (pilot is null)
        {
            action();
        }
        else
        {
            pilot.AdvanceTurnAction(action);
        }
    }

    private static void Run(bool stack, GoldfishCard[] opening,
        Action<TableGame, TableGame.Seat, GoldfishStackPilot?> test, GoldfishCardRules? rules = null,
        bool counter = false, Action<TableGame.Seat, GoldfishStackPilot>? respond = null)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], opening) with { CardRules = rules ?? GoldfishCardRules.Default };
        // With an empty board the legacy counter policy breaks threat ties in turn order.
        decks[3] = Deck([Blank], [counter ? TableAnswerTestDecks.Interaction("Counter target spell.") : Blank]);
        StackAnswer[] answers = counter ? [new StackAnswer(3, 1, 1)] : [];
        GoldfishStackPilot? pilot = null;
        TableGame game = null!;
        pilot = stack ? new GoldfishStackPilot(answers)
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (pilot!.Depth > 0)
                {
                    respond?.Invoke(game.Seats[0], pilot);
                }
            },
        } : null;
        game = new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript
        {
            KeepDeckOrder = true,
            KeepOpeningHand = true,
        }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                active.Player.Hand.RemoveAll(id => id > opening.Length);
                test(game, active, pilot);
                ran = true;
            }
        });
        Assert.True(ran);
    }
}
