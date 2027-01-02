using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishStarshipTests
{
    private const string Defiant = "U.S.S. Defiant, Tough Little Ship";
    private const string DefiantText = "When U.S.S. Defiant enters, destroy up to one target artifact or enchantment.\nStation (Tap another creature you control: Put charge counters equal to its power on this Spacecraft. Station only as a sorcery. It's an artifact creature at 5+.)\n5+ | Flying, hexproof";
    private const string Exchange = "U.S.S. Enterprise-C, Time-Tossed";
    private const string ExchangeText = "When U.S.S. Enterprise-C enters or dies, you may discard your hand. If you do, draw a card for each card discarded this way.\nStation (Tap another creature you control: Put charge counters equal to its power on this Spacecraft. Station only as a sorcery. It's an artifact creature at 3+.)\n3+ | Flying";
    private const string Sweep = "U.S.S. Enterprise-E, Sovereign";
    private const string SweepText = "When U.S.S. Enterprise-E enters, destroy all tapped creatures.\nStation (Tap another creature you control: Put charge counters equal to its power on this Spacecraft. Station only as a sorcery. It's an artifact creature at 8+.)\n8+ | Flying, vigilance";
    private const string Repeat = "U.S.S. Prometheus, Prototype";
    private const string RepeatText = "Station (Tap another creature you control: Put charge counters equal to its power on this Spacecraft. Station only as a sorcery. It's an artifact creature at 4+.)\n4+ | Flying\n8+ | Multivector Assault Mode — Whenever U.S.S. Prometheus deals combat damage to an opponent, it deals that much damage to each other opponent.";
    private const string Shot = "Dawnsire, Sunstar Dreadnought";
    private const string ShotText = "Station (Tap another creature you control: Put charge counters equal to its power on this Spacecraft. Station only as a sorcery. It's an artifact creature at 20+.)\n10+ | Whenever you attack, Dawnsire deals 100 damage to up to one target creature or planeswalker.\n20+ | Flying";

    internal static GoldfishCard TappedSweep() => Read(Sweep, SweepText, ship: true);

    [Fact]
    public void Profile_StationCombatDamage_CoversOnlyMatchedTier()
    {
        var disabled = LocalRules(JsonSerializer.Serialize(new { card = Repeat, enabled = false }));
        Assert.False(Read(Repeat, RepeatText, ship: true).Lines.Last().NeedsReading);
        Assert.True(Read(Repeat, RepeatText, disabled, ship: true).Lines.Last().NeedsReading);
        Assert.True(Read(Repeat, RepeatText.Replace("8+", "7+"), ship: true).Lines.Last().NeedsReading);
    }

    [Theory]
    [InlineData(Defiant, DefiantText)]
    [InlineData(Exchange, ExchangeText)]
    [InlineData(Sweep, SweepText)]
    [InlineData(Repeat, RepeatText)]
    [InlineData(Shot, ShotText)]
    public void Profile_PrintedAndDisabled_RequiresWholeAbility(string name, string text)
    {
        var disabled = LocalRules(JsonSerializer.Serialize(new { card = name, enabled = false }));
        var source = Read(name, text, ship: true);
        Assert.NotEmpty(source.Effects);
        Assert.Empty(Read(name, text, disabled, ship: true).Effects);
        Assert.Empty(Read(name, text.Replace("When", "If"), ship: true).Effects);
        Assert.Empty(Read(name, text).Effects);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_OptionalRemoval_PrefersLargestAndGainsHexproofAtThreshold(bool stack)
    {
        Run(Read(Defiant, DefiantText, ship: true), stack, (seat, _) =>
        {
            var rival = seat.Game.Seats[1];
            var other = AddCreature(rival, Artifact("Spare", 1));
            var target = AddCreature(rival, Artifact("Best", 6));
            var protectedTarget = AddCreature(rival, Artifact("Protected", 7));
            protectedTarget.TemporaryIndestructible = true;
            Assert.True(seat.Player.Cast(1, free: true));
            Assert.True(target.Removed);
            Assert.False(other.Removed);
            Assert.False(protectedTarget.Removed);
            var ship = Assert.Single(seat.Player.Board);
            ship.Charge = 4;
            Assert.False(TableProtection.IsActive(seat.Player, ship));
            ship.Charge = 5;
            Assert.True(TableProtection.IsActive(seat.Player, ship));
            Assert.False(TableProtection.IsIndestructible(seat.Player, ship));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cast_ResponseToEntry_NoRetargetAndSourceMayLeave(bool removeSource)
    {
        bool responded = false;
        Run(Read(Defiant, DefiantText, ship: true), true, (seat, _) =>
        {
            var rival = seat.Game.Seats[1];
            var other = AddCreature(rival, Artifact("Spare", 1));
            var target = AddCreature(rival, Artifact("Best", 6));
            Assert.True(seat.Player.Cast(1, free: true));
            Assert.True(responded);
            Assert.Equal(removeSource, target.Removed);
            Assert.False(other.Removed);
            if (!removeSource)
            {
                Assert.Contains(rival.Player.Board, item => item.Card.Name == "Late");
            }
        }, priority: seat =>
        {
            if (!responded && seat.Player.Board.Count > 0)
            {
                responded = true;
                if (removeSource)
                {
                    seat.Player.Remove(Assert.Single(seat.Player.Board));
                }
                else
                {
                    TableProtection.Grant(seat.Game.Seats[1].Player);
                    AddCreature(seat.Game.Seats[1], Artifact("Late", 9));
                }
            }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Resolve_EntryAndDeathExchange_RedrawsTheCurrentHand(bool stack)
    {
        Run(Read(Exchange, ExchangeText, ship: true), stack, (seat, pilot) =>
        {
            var p = seat.Player;
            int[] before = p.Hand.Where(id => id != 1).ToArray();
            Assert.True(p.Cast(1, free: true));
            Assert.Equal(before.Length, p.Hand.Count);
            Assert.Empty(before.Intersect(p.Hand));
            var after = p.Hand.ToArray();
            var source = Assert.Single(p.Board);
            if (pilot is null)
            {
                p.Remove(source);
            }
            else
            {
                pilot.AdvanceTurnAction(() => p.Remove(source));
            }
            Assert.Equal(after.Length, p.Hand.Count);
            Assert.Empty(after.Intersect(p.Hand));
        });
    }

    [Fact]
    public void Attack_SelfAttackKillsDefender_TeamTriggerStillHitsAnotherSeat()
    {
        Run(Read(Shot, ShotText, ship: true), false, (seat, _) =>
        {
            Assert.True(seat.Player.Cast(1, free: true));
            Assert.Single(seat.Player.Board).Charge = 10;
            var attacker = AddCreature(seat, TableTestDecks.Creature("Drainer", 2,
                new Effect(EffectKind.OpponentLifeLoss, Trigger.SelfAttack, 1)));
            seat.Game.Seats[1].Life = 1;
            var victim = AddCreature(seat.Game.Seats[2], TableTestDecks.Creature("Bystander", 1));
            TableCombat.Attack(seat.Game, seat, [attacker]);
            Assert.NotNull(seat.Game.Seats[1].Loss);
            Assert.True(victim.Removed);
        });
    }

    [Theory]
    [InlineData(false, "fixed")]
    [InlineData(true, "fixed")]
    [InlineData(false, "shrink")]
    [InlineData(true, "shrink")]
    [InlineData(false, "damage")]
    [InlineData(true, "damage")]
    [InlineData(false, "combat")]
    [InlineData(true, "combat")]
    [InlineData(false, "power")]
    [InlineData(true, "power")]
    [InlineData(false, "lethal")]
    [InlineData(true, "lethal")]
    public void Resolve_SimultaneousDeaths_OnlySurvivingOpponentsSeeExchangeDraws(bool stack, string action)
    {
        const string text = "Deathtouch\nWhenever you draw a card, you gain 2 life.\nWhenever an opponent draws a card, they lose 2 life.";
        var source = Card("Sheoldred, the Apocalypse", "Legendary Creature — Phyrexian Praetor", text, "{2}{B}{B}", 4)
            with
        { Power = "4", Toughness = "5" };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }],
            GoldfishCardRules.Default);
        var punisher = Assert.Single(library);
        var witness = TableTestDecks.Creature("Witness", 1, new Effect(EffectKind.LifeGain, Trigger.OtherCreatureDies, 1))
            with
        { Toughness = 1 };
        var owner = Deck([Blank], [Read(Exchange, ExchangeText, ship: true)]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame([owner, Deck([Blank], [punisher, witness]), Deck([Blank], [punisher]), Deck([Blank], [])],
            7, 0, [0, 1, 2, 3], new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Assert.True(seat.Player.Cast(1, free: true));
            var ship = Assert.Single(seat.Player.Board);
            ship.Charge = 3;
            var rival = game.Seats[1];
            var dying = Enter(rival, 1);
            var listener = Enter(rival, 2);
            var survivor = Enter(game.Seats[2], 1);
            GoldfishEffects.AddPowerCounters(game.Seats[2].Player, survivor, 1, notify: false);
            var before = seat.Player.Hand.ToArray();
            Assert.NotEmpty(before);
            double life = seat.Life;
            double rivalLife = rival.Life;
            int damage = action is "damage" or "power" ? 5 : 0;
            bool lethal = action == "lethal";
            bool combat = action == "combat" || lethal;

            void ResolveDeaths()
            {
                switch (action)
                {
                    case "fixed":
                        seat.Sweep(new(TableRemoval.Kind.Sweep, TableRemoval.Victims.Creature, ToughnessLimit: 5));
                        break;
                    case "power":
                        TableCombat.DealDamageByPower(seat.Player, AddCreature(seat, TableTestDecks.Creature("Dealer", 5)));
                        break;
                    case "lethal":
                    case "combat":
                        game.ResolveCombat(seat, rival, lethal ? 42 : 3, 4, 2, false, [ship], [dying, listener]);
                        break;
                    default:
                        game.ResolveVariableSweep(seat, Blank, damage > 0, 5);
                        break;
                }
            }

            if (pilot is null)
            {
                ResolveDeaths();
            }
            else
            {
                pilot.AdvanceTurnAction(ResolveDeaths);
            }

            Assert.DoesNotContain(ship, seat.Player.Board);
            Assert.Empty(rival.Player.Board);
            Assert.Equal(lethal, rival.Loss is not null);
            Assert.Same(survivor, Assert.Single(game.Seats[2].Player.Board));
            Assert.Equal(before.Length, seat.Player.Hand.Count);
            Assert.Empty(before.Intersect(seat.Player.Hand));
            Assert.Equal(life + (combat ? 4 : action == "power" ? 0 : -damage) - 2 * before.Length, seat.Life);
            // The departing listener still sees its fellow creature die exactly once.
            Assert.Equal(lethal ? 0 : rivalLife - (combat ? 1 : damage) + 1, rival.Life);
            ran = true;
        });
        Assert.True(ran);

        static GoldfishPlayer.Permanent Enter(TableGame.Seat owner, int id)
        {
            Assert.True(owner.Player.Hand.Remove(id));
            owner.Player.Resolve(id);
            return owner.Player.Board.Single(permanent => permanent.Id == id);
        }
    }

    [Fact]
    public void RemoveCreatures_SimultaneousShuffle_FinishesBatchBeforeExchange()
    {
        var shuffle = Engine("Ulamog, the Infinite Gyre", "Legendary Creature — Eldrazi",
            GoldfishGraveyardShuffleTests.Printed, "{11}", 11);
        var deck = Deck([Blank], [Read(Exchange, ExchangeText, ship: true), shuffle]);
        var game = new GoldfishGame(deck, null, 1, 0, null,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true });
        var player = game.Player!;
        player.Open();
        player.Hand.Remove(2);
        player.Resolve(2);
        Assert.True(player.Cast(1, free: true));
        var ship = player.Board.Single(p => p.Id == 1);
        ship.Charge = 3;
        int[] before = player.Hand.ToArray();
        Assert.NotEmpty(before);
        player.RemoveCreatures([ship, player.Board.Single(p => p.Id == 2)]);
        Assert.Empty(player.Board);
        Assert.Equal(before.Order(), player.Graveyard.Order());
        Assert.Equal(before.Length, player.Hand.Count);
    }

    [Fact]
    public void Cast_ComboPieceInHand_DeclinesExchange()
    {
        var deck = Deck([Blank], [Read(Exchange, ExchangeText, ship: true), Artifact("Alpha", 1), Artifact("Beta", 1)],
            new GoldfishCombo(["Alpha", "Beta"]));
        var game = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(),
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true });
        var player = game.Player!;
        player.Open();
        Assert.True(player.Policy.IsPiece(2));
        Assert.True(player.Cast(1, free: true));
        Assert.Contains(2, player.Hand);
        Assert.Contains(3, player.Hand);
    }

    [Fact]
    public void Resolve_BouncedSource_DoesNotExchangeTwice()
    {
        Run(Read(Exchange, ExchangeText, ship: true), false, (seat, _) =>
        {
            var p = seat.Player;
            Assert.True(p.Cast(1, free: true));
            var hand = p.Hand.ToArray();
            p.ReturnToHand(Assert.Single(p.Board));
            Assert.All(hand, id => Assert.Contains(id, p.Hand));
            Assert.Contains(1, p.Hand);
        });
    }

    [Fact]
    public void Cast_TappedSweep_RechecksTapAndIndestructibleAtResolution()
    {
        Run(TappedSweep(), true, (seat, _) =>
        {
            var rival = seat.Game.Seats[1];
            var untapped = AddCreature(rival, TableTestDecks.Creature("Ready", 3));
            untapped.Tapped = true;
            var protectedOne = AddCreature(rival, TableTestDecks.Creature("Safe", 2));
            protectedOne.TemporaryIndestructible = true;
            protectedOne.Tapped = true;
            var late = AddCreature(seat.Game.Seats[2], TableTestDecks.Creature("Late", 1));
            Assert.True(seat.Player.Cast(1, free: true));
            Assert.True(late.Removed);
            Assert.False(untapped.Removed);
            Assert.False(protectedOne.Removed);
        }, priority: seat =>
        {
            if (seat.Player.Board.Count > 0)
            {
                seat.Game.Seats[1].Player.Board[0].Tapped = false;
                seat.Game.Seats[2].Player.Board[0].Tapped = true;
            }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Attack_OneTeamEventPerDeclaration_RechecksChargeOnlyWhenTriggered(bool stack)
    {
        Run(Read(Shot, ShotText, ship: true), stack, (seat, pilot) =>
        {
            Assert.True(seat.Player.Cast(1, free: true));
            var ship = Assert.Single(seat.Player.Board);
            var target = AddCreature(seat.Game.Seats[1], TableTestDecks.Creature("Victim", 1) with { ManaValue = 6 });
            var other = AddCreature(seat.Game.Seats[1], TableTestDecks.Creature("Spare", 2));
            void Attack() => seat.Player.Fire(Trigger.TeamAttack);
            ship.Charge = 9;
            if (pilot is null)
            {
                Attack();
            }
            else
            {
                pilot.AdvanceTurnAction(Attack);
            }
            Assert.False(target.Removed);
            ship.Charge = 10;
            if (pilot is null)
            {
                Attack();
            }
            else
            {
                pilot.AdvanceTurnAction(Attack);
            }
            Assert.True(target.Removed);
            Assert.False(other.Removed);
        }, priority: seat =>
        {
            if (seat.Player.Board.Count > 0)
            {
                seat.Player.Board[0].Charge = 0;
            }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Damage_ChargedSourceOnly_HitsOtherOpponentsForActualDamage(bool stack)
    {
        Run(Read(Repeat, RepeatText, ship: true), stack, (seat, pilot) =>
        {
            Assert.True(seat.Player.Cast(1, free: true));
            var ship = Assert.Single(seat.Player.Board);
            void Deal()
            {
                GoldfishEffects.Apply(seat.Player, ship.Card, Trigger.CombatDamage, ship, 3, defendingSeat: 1);
                seat.Player.ResolveTriggers();
            }
            ship.Charge = 7;
            if (pilot is null)
            {
                Deal();
            }
            else
            {
                pilot.AdvanceTurnAction(Deal);
            }
            Assert.All(seat.Game.Seats, current => Assert.Equal(40, current.Life));
            ship.Charge = 8;
            if (pilot is null)
            {
                Deal();
            }
            else
            {
                pilot.AdvanceTurnAction(Deal);
            }
            Assert.Equal(40, seat.Game.Seats[0].Life);
            Assert.Equal(40, seat.Game.Seats[1].Life);
            Assert.Equal(37, seat.Game.Seats[2].Life);
            Assert.Equal(37, seat.Game.Seats[3].Life);
        });
    }

    [Fact]
    public void Load_AnotherShipAndChargeThreshold_ValidatesPrintedNumber()
    {
        const string name = "Cannon";
        const string line = "3+ | Whenever you attack, Cannon deals 7 damage to up to one target creature or planeswalker.";
        GoldfishCardRules Rules(int count) => LocalRules(JsonSerializer.Serialize(new
        {
            card = name,
            note = "Small cannon.",
            abilities = new[] { new { line, requires = "spacecraft", when = "teamAttack", kind = "damage", count,
                target = "creatureOrPlaneswalker", upTo = 1, minimumCharge = 3, policy = "largestVulnerableOpponent" } },
        }));
        Assert.Throws<InvalidDataException>(() => Rules(9));
        var rules = Rules(7);
        var ship = Read(name, ShotText.Replace(ShotText.Split('\n')[1], line), rules, ship: true);
        var effect = Assert.Single(ship.Effects);
        Assert.Equal(3, effect.MinimumCharge);
        Assert.Equal(7, effect.Amount);
    }

    private static GoldfishCard Artifact(string name, int value) =>
        Blank with { Name = name, IsPermanent = true, Types = CardType.Artifact, ManaValue = value };

    private static GoldfishCard Read(string name, string text, GoldfishCardRules? rules = null, bool ship = false, string cost = "{U}")
    {
        var source = Card(name, ship ? "Legendary Artifact — Spacecraft" : "Instant", text, ship ? "{2}" : cost, ship ? 2 : 1);
        if (ship)
        {
            source = source with { Power = "5", Toughness = "5" };
        }
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }],
            rules ?? GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    private static void Run(GoldfishCard source, bool stack, Action<TableGame.Seat, GoldfishStackPilot?> test,
        GoldfishCardRules? rules = null, Action<TableGame.Seat>? priority = null)
    {
        var deck = Deck([Blank], [source]) with
        {
            CardRules = rules ?? GoldfishCardRules.Default,
        };
        TableGame.Seat? current = null;
        bool ran = false;
        var pilot = stack ? new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (current is not null)
                {
                    priority?.Invoke(current);
                }
            },
        } : null;
        var game = new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                current = seat;
                test(seat, pilot);
                current = null;
                ran = true;
            }
        });
        Assert.True(ran);
    }
}
