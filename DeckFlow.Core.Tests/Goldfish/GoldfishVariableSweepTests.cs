using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishVariableSweepTests
{
    private const string Damage = "Sickening Dreams";
    private const string Weaken = "Toxic Deluge";
    private const string DiscardCost = "As an additional cost to cast this spell, discard X cards.";
    private const string LifeCost = "As an additional cost to cast this spell, pay X life.";
    private const string Reduction = "All creatures get -X/-X until end of turn.";
    private const string DamageText = " deals X damage to each creature and each player.";

    private static GoldfishCard Read(string name, string text, GoldfishCardRules? rules = null, string type = "Sorcery")
    {
        var source = Card(name, type, text, "{2}{B}", 3);
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    [Theory]
    [InlineData(Weaken)]
    [InlineData(Damage)]
    public void FromDeck_BoundSweep_ReportsSupportedBoardClear(string name)
    {
        var spell = Read(name, name == Weaken ? LifeCost + "\n" + Reduction : DiscardCost + "\n" + name + DamageText);
        var deck = Deck([Blank], [spell]);
        var role = Assert.Single(TableDeckExplanation.FromDeck(deck).InteractionCards, card => card.Name == name);
        Assert.True(role.Supported);
        Assert.Equal("board clear", role.Role);
    }

    private static GoldfishCardRules Rules(string name, bool damage, int maxX = 2) =>
        LocalRules(JsonSerializer.Serialize(new
        {
            card = name,
            note = "Additional casting cost.",
            variableSweep = new
            {
                costLine = damage ? DiscardCost : LifeCost,
                additionalCost = damage ? "discardCards" : "payLife",
                effectLine = damage ? name + DamageText : Reduction,
                effect = damage ? "damageEachCreatureAndPlayer" : "weakenAllCreatures",
                maxX,
            },
        }));

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Cast_DiscardPayment_TriggersOncePerCardAndDealsDamageToEveryone(bool stack, bool local)
    {
        string name = local ? "Aftershock" : Damage;
        var rules = local ? Rules(name, true) : GoldfishCardRules.Default;
        var card = Read(name, DiscardCost + "\n" + name + DamageText, rules);
        int x = local ? 2 : 3;
        var priest = Read("Confessor", "Whenever a player discards a card, you may gain 1 life.", type: "Creature")
            with
        { Power = 7, Toughness = 7 };
        Run(card, stack, (game, active) =>
        {
            var player = active.Player;
            Assert.True(player.Hand.Remove(2));
            player.Board.Add(new Permanent(priest, 2, 0, false, false, 7));
            var victim = Creature(game.Seats[1], x);
            var safe = Creature(game.Seats[2], x, true);
            game.Seats[3].ProtectedUntilUntap = true;
            int initial = player.Hand.Count;
            Assert.True(player.Cast(1, free: true));
            Assert.Equal(initial - 1 - x, player.Hand.Count);
            Assert.Equal(x + 1, player.Graveyard.Count);
            Assert.Equal(40, active.Life);
            Assert.Equal(40 - x, game.Seats[1].Life);
            Assert.Equal(40 - x, game.Seats[2].Life);
            Assert.Equal(40, game.Seats[3].Life);
            Assert.True(victim.Removed);
            Assert.False(safe.Removed);
        }, partner: priest, rules: rules);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Cast_LifePayment_ReducesOnlyCreaturesPresentAtResolutionUntilCleanup(bool stack, bool local)
    {
        string name = local ? "Thinning Fog" : Weaken;
        var rules = local ? Rules(name, false) : GoldfishCardRules.Default;
        int x = local ? 2 : 4;
        Run(Read(name, LifeCost + "\n" + Reduction, rules), stack, (game, active) =>
        {
            var survivor = Creature(active, x + 2);
            var victim = Creature(game.Seats[1], x, true);
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(40 - x, active.Life);
            Assert.True(victim.Removed);
            Assert.False(survivor.Removed);
            Assert.Equal(-x, survivor.TemporaryPower);
            Assert.Equal(-x, survivor.TemporaryToughness);
            Assert.Equal(0, Creature(active, 1).TemporaryToughness);
            active.Player.EndTurnState();
            Assert.Equal(0, survivor.TemporaryToughness);
        }, rules: rules);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_TwoDamageSweeps_CombineMarkedDamageWithoutReducingToughness(bool stack)
    {
        var spell = Read(Damage, DiscardCost + "\n" + Damage + DamageText);
        Run(spell, stack, (game, active) =>
        {
            var victim = Creature(game.Seats[1], 4);
            // Keep the second spell outside the hand until the first discard is paid.
            Assert.True(active.Player.Hand.Remove(2));
            Assert.True(active.Player.Cast(1, free: true));
            Assert.False(victim.Removed);
            Assert.Equal(0, victim.TemporaryToughness);
            active.Player.Hand.Add(2);
            Assert.True(active.Player.Cast(2, free: true));
            Assert.True(victim.Removed);
        }, partner: spell);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Cast_CounteredSpell_KeepsAdditionalCostWithoutApplyingSweep(bool stack, bool life)
    {
        var card = life ? Read(Weaken, LifeCost + "\n" + Reduction) : Read(Damage, DiscardCost + "\n" + Damage + DamageText);
        // The legacy table answers ordinary threats of mana value five or greater.
        Run(card with { ManaValue = 5 }, stack, (game, active) =>
        {
            var victim = Creature(game.Seats[1], 1);
            int before = active.Player.Hand.Count;
            game.Seats[1].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            Assert.False(active.Player.Cast(1, free: true));
            Assert.Equal(life ? 36 : 40, active.Life);
            Assert.Equal(before - (life ? 1 : 4), active.Player.Hand.Count);
            Assert.Equal(40, game.Seats[1].Life);
            Assert.False(victim.Removed);
            Assert.Contains(1, active.Player.Graveyard);
        }, counter: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_ZeroIsLegal_CannotPayLifeWhileProtectedOrDiscardTheSpellItself(bool stack)
    {
        Run(Read(Weaken, LifeCost + "\n" + Reduction), stack, (game, active) =>
        {
            active.ProtectedUntilUntap = true;
            var victim = Creature(game.Seats[1], 1);
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(40, active.Life);
            Assert.False(victim.Removed);
        });
        Run(Read(Damage, DiscardCost + "\n" + Damage + DamageText), stack, (game, active) =>
        {
            for (int i = 0; i < 7; i++)
            {
                Creature(game.Seats[1], 2);
            }
            var spell = active.Player.Card(1);
            Assert.True(active.Player.Policy.Score(1, spell) > 0);
            active.Player.Hand.RemoveAll(id => id != 1);
            Assert.Equal(0, active.Player.Policy.Score(1, spell));
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(40, game.Seats[1].Life);
            Assert.Equal(1, Assert.Single(active.Player.Graveyard));
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Cast_DisabledOrStaleRule_UnsupportedSweepStaysInHand(bool stack, bool stale)
    {
        var rules = stale ? GoldfishCardRules.Default : LocalRules($$"""{"card":"{{Weaken}}","enabled":false}""");
        var card = Read(Weaken, LifeCost + "\n" + Reduction + (stale ? " Draw a card." : ""), rules);
        Assert.Null(card.VariableSweep);
        Assert.Equal(TableRemoval.Kind.Unsupported, card.TableInteraction.Kind);
        var explanation = TableDeckExplanation.FromDeck(Deck([Blank], [card]) with { CardRules = rules });
        Assert.False(Assert.Single(explanation.InteractionCards, role => role.Name == Weaken).Supported);
        Run(card, stack, (game, active) =>
        {
            Assert.False(active.Player.Cast(1, free: true));
            Assert.Contains(1, active.Player.Hand);
            Assert.Equal(40, active.Life);
        }, rules: rules);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_DelayedCopy_UsesSameXWithoutPayingAgain(bool stack)
    {
        var spell = Read(Weaken, LifeCost + "\n" + Reduction);
        var copy = Read("Galvanic Iteration", "When you next cast an instant or sorcery spell this turn, copy that spell. You may choose new targets for the copy.", type: "Instant");
        Run(spell, stack, (game, active) =>
        {
            var survivor = Creature(game.Seats[1], 10);
            Assert.True(active.Player.Cast(2, free: true));
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(36, active.Life);
            Assert.Equal(-8, survivor.TemporaryToughness);
        }, partner: copy);
    }

    [Fact]
    public void Cast_WithInterveningPayment_HoldsEachSpellsXUntilItsResolution()
    {
        var rules = Rules("Second wave", false, 1);
        var first = Read(Weaken, LifeCost + "\n" + Reduction, rules);
        var second = Read("Second wave", LifeCost + "\n" + Reduction, rules, "Instant");
        TableGame.Seat? caster = null;
        Permanent? victim = null;
        bool responded = false;
        Run(first, true, (game, active) =>
        {
            caster = active;
            victim = Creature(game.Seats[1], 8);
            Assert.True(active.Player.Cast(1, free: true));
            Assert.True(responded);
            Assert.Equal(35, active.Life);
            Assert.Equal(-5, victim.TemporaryToughness);
        }, partner: second, rules: rules, priority: () =>
        {
            if (caster is not null && !responded)
            {
                responded = true;
                Assert.Equal(36, caster.Life);
                Assert.Equal(0, victim!.TemporaryToughness);
                Assert.True(caster.Player.Cast(2, free: true));
                Assert.Equal(35, caster.Life);
            }
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Cast_UntargetedDamageRespectsProtection_StatReductionIgnoresIt(bool stack, bool damage)
    {
        var spell = damage ? Read(Damage, DiscardCost + "\n" + Damage + DamageText) : Read(Weaken, LifeCost + "\n" + Reduction);
        Run(spell, stack, (game, active) =>
        {
            var enemy = game.Seats[1];
            var immune = Creature(enemy, 1, text: "Protection from black");
            var spellproof = Creature(enemy, 1, text: "Protection from spells");
            var colored = Creature(enemy, 1, text: "Protection from colored spells");
            var colors = Creature(enemy, 1, text: "Protection from spells that are one or more colors");
            var ordinary = Creature(enemy, 1, text: "Protection from red");
            var hidden = Creature(enemy, 1, text: "Shroud, hexproof");
            var tribal = Creature(enemy, 1, text: "Protection from Demons and from Dragons");
            var unrelated = Creature(enemy, 1, text: "Protection from enchantments");
            var all = Creature(enemy, 1, text: "Protection from everything");
            var granted = Creature(game.Seats[2], 1);
            Creature(game.Seats[2], 6, text: "Other creatures you control have protection from black.");
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(!damage, immune.Removed);
            Assert.Equal(!damage, spellproof.Removed);
            Assert.Equal(!damage, colored.Removed);
            Assert.Equal(!damage, colors.Removed);
            Assert.Equal(!damage, granted.Removed);
            Assert.True(ordinary.Removed);
            Assert.True(hidden.Removed);
            Assert.True(tribal.Removed);
            Assert.True(unrelated.Removed);
            Assert.Equal(!damage, all.Removed);
        });
    }

    [Fact]
    public void Profile_MismatchedOrUnsupportedPrintedLines_RejectsLocalRule()
    {
        var rules = Rules("Other", false);
        Assert.Throws<InvalidDataException>(() => Read("Other", DiscardCost + "\n" + Reduction, rules));
        Assert.Throws<InvalidDataException>(() => Read("Other", LifeCost + "\n" + Reduction + "\nDraw a card.", rules));
        Assert.Throws<InvalidDataException>(() => Read("Other", LifeCost + "\n" + Reduction, rules, "Creature"));
        Assert.Throws<InvalidDataException>(() => Rules("Other", false, 0));
    }

    private static Permanent Creature(TableGame.Seat owner, int size, bool indestructible = false, string text = "")
    {
        var body = Body("Guard", size, 1) with { Toughness = size, OracleText = text };
        var result = new Permanent(body, -1, 0, false, false, size) { TemporaryIndestructible = indestructible };
        owner.Player.Board.Add(result);
        return result;
    }

    private static void Run(GoldfishCard spell, bool stack, Action<TableGame, TableGame.Seat> act,
        bool counter = false, GoldfishCard? partner = null, GoldfishCardRules? rules = null, Action? priority = null)
    {
        var deck = Deck([Blank], [spell, partner ?? Blank]) with { CardRules = rules ?? GoldfishCardRules.Default };
        var defender = Deck([Blank], [counter ? Interaction("Counter target spell.") : Blank]);
        StackAnswer[] answers = counter ? [new StackAnswer(1, 1, 1)] : [];
        GoldfishStackPilot? pilot = null;
        pilot = stack ? new GoldfishStackPilot(answers)
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (pilot!.Depth > 0)
                {
                    priority?.Invoke();
                }
            },
        } : null;
        var game = new TableGame([deck, defender, Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            ran = true;
            active.Player.Board.Add(new Permanent(Body("Established threat", 7, 7), -1, 0, false, false, 7));
            act(game, active);
        });
        Assert.True(ran);
    }
}
