using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishSpellModeTests
{
    private const string Draw = "Choose one. If you control a Wizard as you cast this spell, you may choose two instead.\n"
        + "• Target player draws two cards.\n• Destroy target artifact.\n• Flame of Anor deals 5 damage to target creature.";
    private const string Life = "Choose one —\n• You gain 4 life.\n• Destroy target enchantment.\n• Put a +1/+1 counter on target creature.";
    private const string Mission = "Put two +1/+1 counters on target creature you control. That creature can't be blocked this turn.";
    private const string Rage = "Target creature gains double strike until end of turn.\n"
        + "Ferocious — That creature also gains trample until end of turn if you control a creature with power 4 or greater.";
    private const string Damage = "Target creature you control deals damage equal to its power to each other creature and each opponent.";
    private const string Local = """
        {
          "card":"Choice",
          "note":"Life mode.",
          "spellMode":{
            "type":"instant","action":"gainLife","count":3,"choice":2,
            "lines":["Choose one —","• Destroy target enchantment.","• You gain 3 life."]
          }
        }
        """;
    private const string LocalText = "Choose one —\n• Destroy target enchantment.\n• You gain 3 life.";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_ModalSpells_ChooseOnlyConfiguredAction(bool pilot)
    {
        var spells = new[]
        {
            Read("Flame of Anor", "Instant", Draw),
            Read("Light of Hope", "Instant", Life),
            Read("Choice", "Instant", LocalText, Local),
        };
        Play(spells, pilot, (active, rival, stack) =>
        {
            var player = active.Player;
            double life = active.Life;
            int hand = player.Hand.Count;
            Assert.True(player.Cast(1, free: true));
            Assert.Equal(hand + 1, player.Hand.Count);
            Assert.True(player.Cast(2, free: true));
            Assert.Equal(life + 4, active.Life);
            Assert.True(player.Cast(3, free: true));
            Assert.Equal(life + 7, active.Life);
        });
    }

    [Fact]
    public void Profile_ModalOverride_RequiresExactSourceModeAndAmount()
    {
        Assert.Throws<InvalidDataException>(() => Read("Choice", "Sorcery", LocalText, Local));
        Assert.Throws<InvalidDataException>(() => Read("Choice", "Instant", LocalText.Replace("3", "4"), Local));
        Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules(Local.Replace("\"choice\":2", "\"choice\":1")));
        Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules(Local.Replace("\"count\":3", "\"count\":4")));
        Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules(Local.Replace("gainLife", "draw")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_DisabledOrStaleSpell_DoesNotGrantCounters(bool disable)
    {
        string? local = disable ? """{"card":"Stealth Mission","enabled":false}""" : null;
        var card = Read("Stealth Mission", "Sorcery", disable ? Mission : Mission.Replace("two", "three"), local);
        Play([card], false, (active, rival, stack) =>
        {
            var ally = Add(active, "Ally", 2);
            active.Player.Cast(1, free: true);
            Assert.Equal(0, ally.PowerCounters);
            Assert.False(ally.TemporaryUnblockable);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_NoLegalTarget_DoesNotCommitSpell(bool pilot)
    {
        Play([Read("Stealth Mission", "Sorcery", Mission)], pilot, (active, rival, stack) =>
        {
            var player = active.Player;
            Assert.False(player.Cast(1, free: true));
            var shrouded = Add(active, "Hidden", 6, "Shroud");
            Assert.False(player.Cast(1, free: true));
            Assert.Contains(1, player.Hand);
            Assert.Equal(0, player.SpellsCastThisTurn);
            var protectedAlly = Add(active, "Ally", 1, "Hexproof");
            Assert.True(player.Cast(1, free: true));
            Assert.Equal(0, shrouded.PowerCounters);
            Assert.Equal(2, protectedAlly.PowerCounters);
        });
    }

    [Theory]
    [InlineData("Stealth Mission", "Sorcery", Mission)]
    [InlineData("Temur Battle Rage", "Instant", Rage)]
    [InlineData("Chandra's Ignition", "Sorcery", Damage)]
    public void Cast_BounceOverTargetedSpell_NoRetargetAndNoRefund(string name, string type, string text)
    {
        var spell = Read(name, type, text);
        Play([spell], true, (active, rival, stack) =>
        {
            var player = active.Player;
            var strongest = Add(active, "First", 5);
            var spare = Add(active, "Next", 4);
            double life = rival.Life;
            rival.Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            stack!.QueueTargetedResponse(rival, 1, new(active, strongest));
            player.Mana.Float(new Mana(ManaColor.Blue, 1));
            Assert.True(player.Mana.Pay(player.CostToPay(1, out int tax), tax));
            player.Cast(1);
            Assert.Equal(StackOutcome.AllTargetsIllegal, stack.RootOutcome);
            Assert.True(strongest.Removed);
            Assert.Equal(life, rival.Life);
            Assert.False(spare.Removed || spare.TemporaryTrample || spare.TemporaryUnblockable);
            Assert.Equal(0, spare.PowerCounters);
            Assert.Equal(0, player.Mana.Available);
            Assert.DoesNotContain(1, player.Hand);
            Assert.Contains(1, player.Graveyard);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Cast_CombatBuffs_PreferAttackerWithoutMakingDefenderIllegal(bool pilot, bool hasAttacker)
    {
        Play([Read("Stealth Mission", "Sorcery", Mission), Read("Temur Battle Rage", "Instant", Rage),
            Read("Chandra's Ignition", "Sorcery", Damage)], pilot, (active, rival, stack) =>
        {
            var player = active.Player;
            var wall = TableTestDecks.AddCreature(active, TableTestDecks.Creature("Wall", 8) with { HasDefender = true });
            var recipient = hasAttacker ? Add(active, "Attacker", 2) : wall;

            Assert.True(player.LegalSpellTarget(player.Card(1), wall));
            Assert.True(player.LegalSpellTarget(player.Card(2), wall));
            Assert.True(player.Cast(1, free: true));
            Assert.True(recipient.TemporaryUnblockable);
            Assert.Equal(2, recipient.PowerCounters);
            Assert.True(player.Cast(2, free: true));
            Assert.True(recipient.TemporaryDoubleStrike);

            double before = rival.Life;
            int power = GoldfishEffects.Power(player, wall);
            Assert.True(player.Cast(3, free: true));
            Assert.Equal(before - power, rival.Life);
            Assert.False(wall.Removed);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Resolve_Buffs_ExpireWithoutChangingBasePowerOrCounters(bool pilot)
    {
        Play([Read("Stealth Mission", "Sorcery", Mission), Read("Temur Battle Rage", "Instant", Rage)], pilot,
            (active, rival, stack) =>
            {
                var player = active.Player;
                var ally = Add(active, "Ally", 2);
                Assert.True(player.Cast(1, free: true));
                Assert.True(ally.TemporaryUnblockable);
                Assert.Equal(2, ally.PowerCounters);
                Assert.True(player.Cast(2, free: true));
                Assert.True(ally.TemporaryTrample);
                Assert.Equal(4, GoldfishEffects.Power(player, ally));
                player.EndTurnState();
                Assert.False(ally.TemporaryTrample || ally.TemporaryUnblockable);
                Assert.Equal(2, ally.PowerCounters);
            });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Resolve_CreatureDamage_SparesSourceAndHitsEachOpponent(bool pilot)
    {
        Play([Read("Chandra's Ignition", "Sorcery", Damage)], pilot, (active, rival, stack) =>
        {
            var source = Add(active, "Leader", 4);
            var ally = Add(active, "Ally", 2);
            var enemy = Add(rival, "Opponent", 3);
            var durable = Add(rival, "Durable", 2);
            durable.TemporaryIndestructible = true;
            var life = active.Game.Seats.Select(seat => seat.Life).ToArray();
            Assert.True(active.Player.Cast(1, free: true));
            Assert.True(ally.Removed && enemy.Removed);
            Assert.False(durable.Removed || source.Removed);
            foreach (var seat in active.Game.Seats)
            {
                Assert.Equal(life[seat.Position] - (seat == active ? 0 : 4), seat.Life);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_SelfDrawMode_RequiresLegalPlayerAtAnnouncement(bool pilot)
    {
        Play([Read("Flame of Anor", "Instant", Draw)], pilot, (active, rival, stack) =>
        {
            active.ProtectedUntilUntap = true;
            Assert.False(active.Player.Cast(1, free: true));
            Assert.Contains(1, active.Player.Hand);
        });
    }

    [Fact]
    public void Resolve_SelfDrawMode_RechecksPlayerAfterPriority()
    {
        Action? protect = null;
        Play([Read("Flame of Anor", "Instant", Draw)], true, (active, rival, stack) =>
        {
            protect = () => active.ProtectedUntilUntap = true;
            int before = active.Player.Library.Length;
            active.Player.Cast(1, free: true);
            Assert.Equal(StackOutcome.AllTargetsIllegal, stack!.RootOutcome);
            Assert.Equal(before, active.Player.Library.Length);
        }, () => protect?.Invoke());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Resolve_InfectWithLifelink_SourceDealsDamageToEachOtherCreatureAndOpponent(bool pilot)
    {
        Play([Read("Chandra's Ignition", "Sorcery", Damage)], pilot, (active, rival, stack) =>
        {
            TableTestDecks.AddCreature(active, TableTestDecks.Creature("Source", 3,
                new Effect(EffectKind.Infect, Trigger.Continuous, 1),
                new Effect(EffectKind.Lifelink, Trigger.Continuous, 1)));
            var survivor = Add(rival, "Survivor", 5);
            var victim = Add(rival, "Victim", 2);
            victim.TemporaryIndestructible = true;
            double life = active.Life;
            double opposing = rival.Life;
            Assert.True(active.Player.Cast(1, free: true));
            Assert.Equal(life + 15, active.Life);
            Assert.Equal(opposing, rival.Life);
            Assert.Equal(3, rival.Poison);
            Assert.True(victim.Removed);
            Assert.Equal(-3, survivor.PowerCounters);
        });
    }

    [Fact]
    public void Profile_RenamedDamageSpell_RequiresBundledInstruction()
    {
        var local = $$"""
            {"card":"Shockwave","note":"An alternate name.","spellMode":{
              "type":"sorcery","action":"damageOthersByPower","target":"strongestReadyAlly","lines":["{{Damage}}"]
            }
            }
            """;
        Assert.NotNull(Read("Shockwave", "Sorcery", Damage, local).SpellMode);
        Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules(local.Replace("each opponent", "each player")));
    }

    [Fact]
    public void Cast_SelfDrawAfterGainingHexproof_StillDraws()
    {
        var protection = Read("Ward", "Instant", "You gain hexproof until end of turn.");
        Play([protection, Read("Flame of Anor", "Instant", Draw)], true, (active, rival, stack) =>
        {
            var player = active.Player;
            Assert.True(player.Cast(1, free: true));
            Assert.True(stack!.HasPlayerHexproof(active.Position));
            int before = player.Library.Length;
            Assert.True(player.Cast(2, free: true));
            Assert.Equal(before - 2, player.Library.Length);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Cast_OnlyTargetProducesNeededMana_TapsAndResolvesOnSameTarget(bool pilot, bool combo)
    {
        Play([Read("Stealth Mission", "Sorcery", Mission)], pilot, (active, rival, stack) =>
        {
            var source = TableTestDecks.AddCreature(active, TableTestDecks.Creature("Guide", 3) with
            {
                PermanentMana = new Mana(ManaColor.Blue, 1),
            });
            Assert.True(active.Player.Ready(source));
            if (combo)
            {
                Assert.True(active.Player.Driver.ResolveComboPieces([1], null, []));
            }
            else
            {
                Assert.Equal(GoldfishCastResult.Progress, active.Player.Policy.CastNext());
            }
            Assert.True(source.Tapped);
            Assert.Equal(2, source.PowerCounters);
            Assert.False(source.Removed);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_OtherManaAvailable_KeepsPreferredTargetUntapped(bool pilot)
    {
        Play([Read("Stealth Mission", "Sorcery", Mission)], pilot, (active, rival, stack) =>
        {
            var source = TableTestDecks.AddCreature(active, TableTestDecks.Creature("Guide", 3) with
            {
                PermanentMana = new Mana(ManaColor.Blue, 1),
            });
            var helper = TableTestDecks.AddCreature(active, TableTestDecks.Creature("Assistant", 1) with
            {
                PermanentMana = new Mana(ManaColor.Blue, 1),
            });
            Assert.Equal(GoldfishCastResult.Progress, active.Player.Policy.CastNext());
            Assert.True(helper.Tapped);
            Assert.False(source.Tapped);
            Assert.Equal(2, source.PowerCounters);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_DoubleStrikeRequiresTappingItsAttacker_SavesSpell(bool pilot)
    {
        Play([Read("Temur Battle Rage", "Instant", Rage)], pilot, (active, rival, stack) =>
        {
            var attacker = TableTestDecks.AddCreature(active, TableTestDecks.Creature("Guide", 3) with
            {
                PermanentMana = new Mana(ManaColor.Blue, 1),
            });
            Assert.True(active.Player.Ready(attacker));
            Assert.NotEqual(GoldfishCastResult.Progress, active.Player.Policy.CastNext());
            Assert.Contains(1, active.Player.Hand);
            Assert.False(attacker.Tapped || attacker.TemporaryDoubleStrike);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_OnlyTargetMustBeSacrificed_DoesNotPayOrCommit(bool pilot)
    {
        Play([Read("Stealth Mission", "Sorcery", Mission)], pilot, (active, rival, stack) =>
        {
            var source = TableTestDecks.AddCreature(active, TableTestDecks.Creature("Guide", 3) with
            {
                SacrificeMana = new Mana(ManaColor.Blue, 1),
            });
            Assert.NotEqual(GoldfishCastResult.Progress, active.Player.Policy.CastNext());
            Assert.Contains(1, active.Player.Hand);
            Assert.False(source.Removed || source.Tapped);
        });
    }

    private static Permanent Add(TableGame.Seat seat, string name, int power, string text = "") =>
        TableTestDecks.AddCreature(seat, TableTestDecks.Creature(name, power) with { Toughness = power, OracleText = text });

    private static void Play(GoldfishCard[] hand, bool pilot, Action<TableGame.Seat, TableGame.Seat, GoldfishStackPilot?> act,
        Action? beforePriority = null)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], hand);
        decks[1] = Deck([Blank], [TableAnswerTestDecks.Interaction("Return target creature to its owner's hand.")]);
        var stack = pilot ? new GoldfishStackPilot { UseCardModels = true, BeforePriority = _ => beforePriority?.Invoke() } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: stack);
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                act(active, game.Seats[1], stack);
                Assert.Null(stack?.StopReason);
            }
        });
    }

    private static GoldfishCard Read(string name, string type, string text, string? local = null)
    {
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Leader", "Legendary Creature", ""), IsCommander = true, Quantity = 1 },
            new DeckCardEntry { Card = Card(name, type, text, "{U}", 1), Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: local is null ? GoldfishCardRules.Default : GoldfishMerchantTests.LocalRules(local));
        return deck.Library.Single(card => card.Name == name);
    }
}
