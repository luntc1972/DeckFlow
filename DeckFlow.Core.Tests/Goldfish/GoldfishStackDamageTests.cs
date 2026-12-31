using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using static DeckFlow.Core.Goldfish.GoldfishStackPilot;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks combat damage as creatures change size and priority passes.</summary>
public sealed class GoldfishStackDamageTests
{
    private static GoldfishCard Unsummon => Interaction("Return target creature to its owner's hand.");

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    public void Run_DamagedConstructShrinks_CleanupClearsDamageButNotCounters(bool firstStrike, bool nextTurn, bool infect)
    {
        var urza = Creature("Urza, Lord High Artificer", 1) with { IsLegendary = true };
        var gandalf = Creature("Gandalf the White", 4) with { IsLegendary = true };
        var guard = Body("Guard", 1, 1) with
        {
            OracleText = firstStrike ? "First strike" : "",
            Effects = infect ? [new Effect(EffectKind.Infect, Trigger.Continuous, 1)] : [],
        };
        var step = nextTurn ? TurnStep.Draw : firstStrike ? TurnStep.FirstStrikeDamage : TurnStep.CombatDamage;
        GoldfishPlayer.Permanent[] constructs = [];
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        bool responded = false;
        bool checkedDamage = false;
        pilot = new GoldfishStackPilot
        {
            BeforePriority = position =>
            {
                if (!responded && position == 1 && pilot.CurrentStep == step)
                {
                    responded = true;
                    Assert.Equal(infect ? 1 : 2, GoldfishEffects.Toughness(game.Seats[0].Player, constructs[0]));
                    pilot.QueueTargetedResponse(game.Seats[1], 3, new Aim(game.Seats[0], constructs[1]));
                }
            },
        };
        game = Table(pilot, [urza, gandalf], [guard, Island, Unsummon]);
        var defender = game.Seats[1];
        defender.Life = 3;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                Assert.True(active.Player.Cast(2, free: true));
                Assert.True(active.Player.Cast(1, free: true));
                constructs = active.Player.Board.Where(p => p.Card.Name == "Construct").ToArray();
                Assert.Equal(2, constructs.Length);
                Assert.True(defender.Player.Hand.Remove(1));
                defender.Player.Resolve(1);
                Assert.True(defender.Player.Hand.Remove(2));
                defender.Player.EnterLand(2, forceTapped: false);
            }
            if (game.Turn == 5)
            {
                foreach (var creature in active.Player.Board.Where(p => !p.Artifact))
                {
                    creature.Tapped = true;
                }
                pilot.AdvanceTurnAction(() => GoldfishCombat.Attack(active.Player), TurnStep.EndOfCombat);
            }
            if (nextTurn && game.Turn == 6)
            {
                pilot.AdvanceTurnAction(() => active.Player.Draw(1));
            }
            if (game.Turn == (nextTurn ? 6 : 5))
            {
                Assert.True(responded);
                Assert.True(constructs[1].Removed);
                Assert.Equal(!nextTurn || infect, constructs[0].Removed);
                Assert.Equal(firstStrike, defender.Player.Board.Any(p => p.Creature));
                Assert.Equal(0, pilot.UnusedAnswers);
                checkedDamage = true;
            }
        });
        Assert.True(checkedDamage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Run_LethalTrampleAndSmallFlyer_BlocksTrampleWithTougherFlyer(bool flyerFirst)
    {
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        double? life = null;
        pilot = new GoldfishStackPilot
        {
            BeforePriority = seat =>
            {
                if (game.Turn == 5 && seat == 0 && pilot.CurrentStep == TurnStep.EndOfCombat)
                {
                    life = game.Seats[1].Life;
                }
            },
        };
        var trampler = Body("Trampler", 6, 0) with { TrampleCharge = 0 };
        var flyer = Body("Flyer", 1, 0) with { HasFlying = true, Toughness = 6 };
        var guard = Body("Guard", 1, 0);
        game = Table(pilot, [trampler, Body("Bird", 2, 0) with { HasFlying = true }],
            flyerFirst ? [flyer, guard] : [guard, flyer]);
        game.Seats[1].Life = 5;
        game.Run(default);

        Assert.Equal(3d, life);
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Run_LethalInfectAndFlying_ReservesOnlyFlyingBlocker(bool flyerFirst)
    {
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        double? life = null;
        int? poison = null;
        pilot = new GoldfishStackPilot
        {
            BeforePriority = seat =>
            {
                if (game.Turn == 5 && seat == 0 && pilot.CurrentStep == TurnStep.EndOfCombat)
                {
                    life = game.Seats[1].Life;
                    poison = game.Seats[1].Poison;
                }
            },
        };
        var infector = Body("Infector", 1, 0) with
        {
            Effects = [new Effect(EffectKind.Infect, Trigger.Continuous, 1)],
        };
        var flyer = Body("Flyer", 1, 0) with { HasFlying = true };
        var guard = Body("Guard", 1, 0);
        game = Table(pilot, [Body("Dragon", 5, 0) with { HasFlying = true }, infector],
            flyerFirst ? [flyer, guard] : [guard, flyer]);
        game.Seats[1].Poison = 9;
        game.Seats[1].Life = 5;
        game.Run(default);

        Assert.Equal(5d, life);
        Assert.Equal(9, poison);
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Run_DefenderNearPoisonLimit_StopsInfectInsteadOfBiggerAttacker(bool bounce)
    {
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        double? life = null;
        int? poison = null;
        pilot = new GoldfishStackPilot
        {
            BeforePriority = seat =>
            {
                if (game.Turn == 5 && seat == 0 && pilot.CurrentStep == TurnStep.EndOfCombat)
                {
                    life = game.Seats[1].Life;
                    poison = game.Seats[1].Poison;
                }
            },
        };
        var infector = Body("Infector", 2, 1) with
        {
            Effects = [new Effect(EffectKind.Infect, Trigger.Continuous, 1)],
        };
        game = Table(pilot, [Island, Body("Giant", 5, 0), infector], [Island, bounce ? Unsummon : Body("Guard", 1, 1)]);
        game.Seats[1].Poison = 8;
        game.Run(default);

        Assert.Equal(8, poison);
        Assert.Equal(35d, life);
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Run_LethalInfect_ReservesEnoughBlockersBeforeSafeTrades(bool multiple)
    {
        var infector = Body("Infector", 2, 0) with { Effects = [new Effect(EffectKind.Infect, Trigger.Continuous, 1)] };
        var guard = Body("Guard", multiple ? 1 : 3, 0);
        var attacker = Body("Attacker", multiple ? 5 : 2, 0);
        TableGame game = null!;
        int? poison = null;
        GoldfishStackPilot pilot = null!;
        pilot = new GoldfishStackPilot
        {
            BeforePriority = seat =>
            {
                if (game.Turn == 5 && seat == 0 && pilot.CurrentStep == TurnStep.EndOfCombat)
                {
                    poison = game.Seats[1].Poison;
                }
            },
        };
        game = Table(pilot, [attacker, infector, multiple ? infector : Blank], [guard, multiple ? guard : Blank]);
        game.Seats[1].Poison = 8;
        game.Run(default);

        Assert.Equal(8, poison);
    }

    [Fact]
    public void Run_InfectCommanderNearTwentyOne_BlocksCommanderEvenWhenPoisonIsNotLethal()
    {
        var commander = Body("Commander", 2, 1) with { Effects = [new Effect(EffectKind.Infect, Trigger.Continuous, 1)] };
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        int? total = null;
        pilot = new GoldfishStackPilot
        {
            BeforePriority = seat =>
            {
                if (game.Turn == 5 && seat == 0 && pilot.CurrentStep == TurnStep.EndOfCombat)
                {
                    total = game.Seats[1].CommanderDamage![(0, 0)];
                }
            },
        };
        var attacker = Deck([commander], [Island, Body("Giant", 5, 0)]);
        var defender = Deck([Blank], [Body("Guard", 1, 0)]);
        game = new TableGame([attacker, defender, Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Seats[1].CommanderDamage = new() { [(0, 0)] = 19 };
        game.Run(default);

        Assert.Equal(19, total);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Run_EqualPowerAttackers_BouncingConstructAlsoShrinksOtherConstruct(int guards)
    {
        var urza = Creature("Urza, Lord High Artificer", 1) with { IsLegendary = true };
        var gandalf = Creature("Gandalf the White", 4) with { IsLegendary = true };
        var pilot = new GoldfishStackPilot();
        var bear = Body("Bear", 2, 1);
        var guard = Body("Guard", 1, 1);
        var game = Table(pilot, [bear, urza, gandalf, bear], [Island, Unsummon, guard, guard]);
        var defender = game.Seats[1];
        defender.Life = guards > 0 ? 2 : 4;
        pilot.UseTablePolicy();
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                int[] order = guards switch
                {
                    0 => [1, 3, 2],
                    1 => [3, 2, 1],
                    _ => [3, 2, 1, 4],
                };
                foreach (int id in order)
                {
                    Assert.True(active.Player.Cast(id, free: true));
                }
                for (int i = 0; i < guards; i++)
                {
                    Assert.True(defender.Player.Hand.Remove(3 + i));
                    defender.Player.Resolve(3 + i);
                }
                Assert.True(defender.Player.Hand.Remove(1));
                defender.Player.EnterLand(1, forceTapped: false);
            }
            if (game.Turn == 5)
            {
                foreach (var creature in active.Player.Board.Where(p => p.Card.IsLegendary))
                {
                    creature.Tapped = true;
                }
                pilot.AdvanceTurnAction(() => GoldfishCombat.Attack(active.Player), TurnStep.EndOfCombat);
            }
        });

        Assert.Equal(1, defender.Life);
        Assert.Null(defender.Loss);
    }

    [Theory]
    [InlineData(true, false, 2)]
    [InlineData(true, true, 1)]
    [InlineData(false, false, 1)]
    public void CombatBounces_CombinedCost_UsesOnlyAvailableBlueMana(bool blue, bool tapped, int expected)
    {
        var pilot = new GoldfishStackPilot();
        var game = Table(pilot, [], [Island, blue ? Island : Land, Unsummon, Unsummon]);
        pilot.UseTablePolicy();
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var defender = game.Seats[1];
            var player = defender.Player;
            Assert.True(player.Hand.Remove(1));
            Assert.True(player.Hand.Remove(2));
            player.EnterLand(1, forceTapped: false);
            player.EnterLand(2, forceTapped: tapped);

            Assert.Equal(expected, pilot.CombatBounces(defender, 2).Count);
            Assert.Equal(1, pilot.CombatBounces(defender, 1).Count);
            Assert.False(player.Board[0].Tapped);
            Assert.Equal(tapped, player.Board[1].Tapped);
            Assert.Contains(3, player.Hand);
            Assert.Contains(4, player.Hand);
        });
    }

    [Theory]
    [InlineData(1, 2, false)]
    [InlineData(1, 2, true)]
    [InlineData(2, 1, false)]
    public void Run_ConstructShrink_PlansBlocksWithAvailableBounces(int bounces, int expectedLife, bool bearFirst)
    {
        var urza = Creature("Urza, Lord High Artificer", 1) with { IsLegendary = true };
        var gandalf = Creature("Gandalf the White", 4) with { IsLegendary = true };
        var bear = Body("Bear", 2, 1);
        var guard = Body("Guard", 1, 1) with { Toughness = 2 };
        var pilot = new GoldfishStackPilot();
        var game = Table(pilot, [gandalf, urza, bear, bear, bear], [guard, Island, Unsummon, Island, Unsummon]);
        var defender = game.Seats[1];
        defender.Life = 4;
        pilot.UseTablePolicy();
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                // One Bear allows a safe block on a shrunken Construct. Three Bears require blocking a Bear.
                int attackers = bounces == 1 ? 3 : 5;
                int[] order = bearFirst ? [3, 1, 2] : Enumerable.Range(1, attackers).ToArray();
                foreach (int id in order)
                {
                    Assert.True(active.Player.Cast(id, free: true));
                }
                Assert.True(defender.Player.Hand.Remove(1));
                defender.Player.Resolve(1);
                for (int i = 1; i <= bounces; i++)
                {
                    Assert.True(defender.Player.Hand.Remove(2 * i));
                    defender.Player.EnterLand(2 * i, forceTapped: false);
                }
            }
            if (game.Turn == 5)
            {
                foreach (var legend in active.Player.Board.Where(p => p.Card.IsLegendary))
                {
                    legend.Tapped = true;
                }
                pilot.AdvanceTurnAction(() => GoldfishCombat.Attack(active.Player), TurnStep.EndOfCombat);
            }
        });

        Assert.Equal(expectedLife, defender.Life);
        Assert.Equal(bounces, defender.Player.Board.Count(p => p.Land));
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
        Assert.Null(defender.Loss);
        Assert.Equal(bounces == 1, defender.Player.Board.Any(p => p.Creature));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(1, false)]
    public void Run_LethalInfectAndScalingAttackers_OnlyTwoBouncesAndBlockingInfectSaveDefender(int islands, bool survives)
    {
        var gandalf = Creature("Gandalf the White", 4) with { IsLegendary = true };
        var urza = Creature("Urza, Lord High Artificer", 1) with { IsLegendary = true };
        var blink = Interaction("Exile target creature you control, then return that card to the battlefield under your control.",
            cost: "{W}");
        var infector = Body("Infector", 1, 1) with { Effects = [new Effect(EffectKind.Infect, Trigger.Continuous, 1)] };
        var pilot = new GoldfishStackPilot();
        var game = Table(pilot, [gandalf, urza, blink, infector], [Body("Guard", 1, 1), Island, Island, Unsummon, Unsummon]);
        var defender = game.Seats[1];
        defender.Life = 5;
        defender.Poison = 9;
        pilot.UseTablePolicy();
        bool attacked = false;
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                Assert.True(active.Player.Cast(1, free: true));
                Assert.True(active.Player.Cast(2, free: true));
                var source = Assert.Single(active.Player.Board, p => p.Id == 2);
                Assert.True(pilot.CastTargeted(active, 3, new Aim(active, source)));
                Assert.True(active.Player.Cast(4, free: true));
                Assert.True(defender.Player.Hand.Remove(1));
                defender.Player.Resolve(1);
                for (int id = 2; id < 2 + islands; id++)
                {
                    Assert.True(defender.Player.Hand.Remove(id));
                    defender.Player.EnterLand(id, forceTapped: false);
                }
            }
            if (game.Turn == 5)
            {
                foreach (var legend in active.Player.Board.Where(p => p.Card.IsLegendary))
                {
                    legend.Tapped = true;
                }
                var constructs = active.Player.Board.Where(p => p.Card.Name == "Construct").ToArray();
                Assert.Equal(4, constructs.Length);
                Assert.All(constructs, p => Assert.Equal(4, p.Power));
                pilot.AdvanceTurnAction(() => GoldfishCombat.Attack(active.Player), TurnStep.EndOfCombat);
                attacked = true;

                Assert.Equal(survives, defender.Loss is null);
                Assert.Equal(islands, defender.Player.Board.Count(p => p.Land && p.Tapped));
                if (survives)
                {
                    // The Guard trades with the infector. Both unblocked Constructs shrink to 2/2.
                    Assert.Equal(1, defender.Life);
                    Assert.Equal(9, defender.Poison);
                    Assert.Equal(2, constructs.Count(p => !p.Removed && p.Power == 2));
                    Assert.DoesNotContain(active.Player.Board, p => p.Id == 4);
                    Assert.DoesNotContain(4, active.Player.Hand);
                    Assert.DoesNotContain(defender.Player.Board, p => p.Creature);
                }
            }
        });
        Assert.True(attacked);
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    [Fact]
    public void Run_SafeBlockAlreadySavesDefender_PreservesBlocker()
    {
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        bool? survived = null;
        pilot = new GoldfishStackPilot
        {
            BeforePriority = seat =>
            {
                if (game.Turn == 5 && seat == 0 && pilot.CurrentStep == TurnStep.EndOfCombat)
                {
                    Assert.Equal(2, game.Seats[1].Life);
                    survived = game.Seats[1].Player.Board.Any(p => p.Creature);
                }
            },
        };
        var bear = Body("Bear", 2, 0);
        game = Table(pilot, [Body("Giant", 5, 0), bear, bear], [Body("Guard", 3, 0), Island, Unsummon]);
        game.Seats[1].Life = 4;
        game.Run(default);
        Assert.True(survived);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Run_TwoLethalInfectAttackers_ReevaluatesAfterEachBounce(bool extraAttacker)
    {
        var infector = Body("Infector", 2, 0) with { Effects = [new Effect(EffectKind.Infect, Trigger.Continuous, 1)] };
        var pilot = new GoldfishStackPilot();
        var game = Table(pilot, [infector, infector, Body("Giant", 5, 0)], [Island, Island, Unsummon, Unsummon]);
        var defender = game.Seats[1];
        defender.Poison = 8;
        pilot.UseTablePolicy();
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                if (extraAttacker)
                {
                    Assert.True(active.Player.Cast(3, free: true));
                }
                foreach (int id in new[] { 1, 2 })
                {
                    Assert.True(active.Player.Cast(id, free: true));
                    Assert.True(defender.Player.Hand.Remove(id));
                    defender.Player.EnterLand(id, forceTapped: false);
                }
            }
            if (game.Turn == 5)
            {
                pilot.AdvanceTurnAction(() => GoldfishCombat.Attack(active.Player), TurnStep.EndOfCombat);
            }
        });

        Assert.Equal(8, defender.Poison);
        Assert.Null(defender.Loss);
        Assert.All(defender.Player.Board, p => Assert.True(p.Land));
        Assert.DoesNotContain(3, defender.Player.Hand);
        Assert.DoesNotContain(4, defender.Player.Hand);
    }

    private static TableGame Table(GoldfishStackPilot pilot, GoldfishCard[] first, GoldfishCard[] second) =>
        new([Deck([Blank], first), Deck([Blank], second), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
}
