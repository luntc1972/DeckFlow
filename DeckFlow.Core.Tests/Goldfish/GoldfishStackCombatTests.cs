using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks table combat through the ordinary stack pilot.</summary>
public sealed class GoldfishStackCombatTests
{
    private static GoldfishCard Unsummon => Interaction("Return target creature to its owner's hand.");

    [Fact]
    public void Run_CommanderDamage_ReachesTwentyOneBeforeLethalLifeDamage()
    {
        var pilot = new GoldfishStackPilot();
        var game = Table(pilot, Deck([Body("Commander", 21, 1)], [Island]));
        game.Run(default);

        Assert.Same(game.Seats[0], game.Winner);
        Assert.All(game.Seats.Skip(1), seat =>
        {
            Assert.Equal(19, seat.Life);
            Assert.Equal(TableLossCause.CommanderDamage, seat.Loss?.Cause);
        });
    }

    [Fact]
    public void Run_Infect_EliminatesOnTenPoisonWithLifeUnchanged()
    {
        var infect = Body("Infector", 10, 1) with
        {
            Effects = [new Effect(EffectKind.Infect, Trigger.Continuous, 1)],
        };
        var game = Table(new GoldfishStackPilot(), Pack(Island, infect));
        game.Run(default);

        Assert.Same(game.Seats[0], game.Winner);
        Assert.All(game.Seats.Skip(1), seat =>
        {
            Assert.Equal(10, seat.Poison);
            Assert.Equal(40, seat.Life);
            Assert.Equal(TableLossCause.Poison, seat.Loss?.Cause);
        });
    }

    [Fact]
    public void Run_UnblockedLethalThreat_DefenderBouncesBeforeDamage()
    {
        var pilot = new GoldfishStackPilot { RecordTrace = true };
        var game = Table(pilot, Pack(Island, Body("Giant", 40, 1)), Pack(Island, Unsummon));
        game.Run(default);

        Assert.Contains(pilot.Trace, line => line.Contains("seat=1 card=2 targets=1", StringComparison.Ordinal));
        Assert.Same(game.Seats[0], game.Winner);
        int firstDamage = pilot.Trace.ToList().IndexOf("Priority CombatDamage");
        Assert.True(firstDamage > 0);
        Assert.DoesNotContain("Life seat=1 amount=-40", pilot.Trace.Take(firstDamage));
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    [Fact]
    public void Run_LethalCommander_CountersBounceToProtectItself()
    {
        var pilot = new GoldfishStackPilot { RecordTrace = true };
        var first = Deck([Body("Commander", 21, 1)], [Island, Interaction("Counter target spell.")]);
        var game = Table(pilot, first, Pack(Island, Unsummon));
        game.Run(default);

        Assert.Equal(1, game.Seats[0].CounterspellsUsed);
        Assert.Equal(1, game.Seats[1].SpellsCountered);
        Assert.Equal(TableLossCause.CommanderDamage, game.Seats[1].Loss?.Cause);
        Assert.Equal(4, game.Seats[0].OwnTurns);
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    [Theory]
    [InlineData("DeclareAttackers", 0)]
    [InlineData("DeclareBlockers", 40)]
    public void Run_ActiveSeatBouncesBlocker_OnlyUnblockedAttackerDealsDamage(string step, int life)
    {
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        bool cast = false;
        double? afterDamage = null;
        pilot = new GoldfishStackPilot
        {
            BeforePriority = seat =>
            {
                if (seat != 0 || game.Round != 2 || game.Turn != 5)
                {
                    return;
                }
                if (!cast && pilot.CurrentStep?.ToString() == step)
                {
                    var blocker = Assert.Single(game.Seats[1].Player.Board, permanent => permanent.Creature);
                    pilot.QueueTargetedResponse(game.Seats[0], 3, new(game.Seats[1], blocker));
                    cast = true;
                }
                if (pilot.CurrentStep == GoldfishStackPilot.TurnStep.CombatDamage)
                {
                    afterDamage = game.Seats[1].Life;
                }
            },
        };
        // Only this defender has low enough life to be attacked for lethal.
        game = Table(pilot, Pack(Island, Body("Giant", 40, 1), Unsummon), Pack(Island, Body("Guard", 1, 1)));
        foreach (var other in game.Seats.Skip(2))
        {
            other.Life = 50;
        }
        game.Run(default);

        Assert.True(cast);
        Assert.Equal((double?)life, afterDamage);
        Assert.Equal(0, pilot.UnusedAnswers);
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    [Fact]
    public void Run_NoAttackers_GivesPriorityBeforeSkippingBlocksAndDamage()
    {
        var pilot = new GoldfishStackPilot { RecordTrace = true };
        var game = Table(pilot, Pack());
        game.Run(default);

        Assert.Equal(["Priority Upkeep", "Priority Draw", "Priority PrecombatMain", "Priority BeginningOfCombat",
            "Priority DeclareAttackers", "Priority EndOfCombat", "Priority PostcombatMain", "Priority EndStep",
            "Priority Upkeep"], pilot.Trace.Take(9));
    }

    [Theory]
    [InlineData("First strike", false, 38)]
    [InlineData("Double strike", false, 36)]
    [InlineData("Double strike", true, 38)]
    [InlineData("Double strike, vigilance", false, 36, true)]
    [InlineData("First strike, vigilance", false, 38, true)]
    public void Run_StrikeDamage_PassesPriorityBetweenDamageSteps(string keyword, bool bounce, int life, bool profiled = false)
    {
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        var damageSteps = new List<double>();
        bool responded = false;
        pilot = new GoldfishStackPilot
        {
            UseCardModels = profiled,
            BeforePriority = seat =>
            {
                if (game.Turn != 5 || seat != 0)
                {
                    return;
                }
                if (pilot.CurrentStep == GoldfishStackPilot.TurnStep.FirstStrikeDamage && damageSteps.Count == 0)
                {
                    damageSteps.Add(game.Seats[1].Life);
                    if (bounce)
                    {
                        var source = Assert.Single(game.Seats[0].Player.Board, p => p.Creature);
                        pilot.QueueTargetedResponse(game.Seats[1], 2, new(game.Seats[0], source));
                        responded = true;
                    }
                }
                else if (pilot.CurrentStep == GoldfishStackPilot.TurnStep.CombatDamage)
                {
                    damageSteps.Add(game.Seats[1].Life);
                }
            },
        };
        var creature = Body("Duelist", 2, 1) with
        {
            OracleText = keyword,
            Effects = keyword == "Double strike" ? [new Effect(EffectKind.DoubleStrike, Trigger.Continuous, 1)] : [],
        };
        if (profiled)
        {
            var data = GoldfishCardProfilerTests.Card("Duelist", "Creature", keyword, "{U}", 1) with
            {
                Power = "2",
                Toughness = "2",
            };
            creature = GoldfishCardProfilerTests.Profile(data).Library.First(card => card.Name == data.Name);
        }
        game = Table(pilot, Pack(Island, creature), Pack(Island, Unsummon));
        game.Run(default);

        Assert.Equal([38d, life], damageSteps);
        Assert.Equal(bounce, responded);
        Assert.Equal(0, pilot.UnusedAnswers);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Run_StrikeInBlockedCombat_UsesSurvivorsAndMarkedDamage(bool doubleStrikeAttacker)
    {
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        var survivors = new List<(bool Attacker, bool Blocker)>();
        pilot = new GoldfishStackPilot
        {
            BeforePriority = seat =>
            {
                if (game.Turn == 5 && seat == 0 && pilot.CurrentStep is GoldfishStackPilot.TurnStep.FirstStrikeDamage
                    or GoldfishStackPilot.TurnStep.CombatDamage)
                {
                    survivors.Add((game.Seats[0].Player.Board.Any(p => p.Id == 2), game.Seats[1].Player.Board.Any(p => p.Creature)));
                }
            },
        };
        var attacker = Body("Duelist", 2, 1) with { Toughness = 2 };
        var blocker = Body("Guard", 2, 1) with { Toughness = 2 };
        if (doubleStrikeAttacker)
        {
            attacker = attacker with
            {
                OracleText = "Double strike",
                Effects = [new Effect(EffectKind.DoubleStrike, Trigger.Continuous, 1)],
            };
            blocker = blocker with { Power = 1, Toughness = 3 };
        }
        else
        {
            blocker = blocker with { OracleText = "First strike" };
        }
        // The second attacker makes the attack lethal even through a safe first-strike block.
        game = Table(pilot, Pack(Island, attacker, doubleStrikeAttacker ? Blank : Body("Scout", 1, 0)), Pack(Island, blocker));
        game.Seats[1].Life = doubleStrikeAttacker ? 4 : 1;
        game.Run(default);

        (bool, bool)[] expected = doubleStrikeAttacker
            ? [(true, true), (true, false)]
            : [(false, true), (false, true)];
        Assert.Equal(expected, survivors);
    }

    [Theory]
    [InlineData("DeclareAttackers")]
    [InlineData("DeclareBlockers")]
    public void Run_DefenderLeavesAfterDeclaration_SurvivorsKeepPriority(string step)
    {
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        List<string> windows = [];
        bool cast = false;
        pilot = new GoldfishStackPilot
        {
            BeforePriority = seat =>
            {
                if (game.Turn == 5 && seat == 0 && pilot.CurrentStep is { } window)
                {
                    windows.Add(window.ToString());
                    if (!cast && window.ToString() == step)
                    {
                        var commander = Assert.Single(game.Seats[0].Player.Board, p => p.Creature);
                        pilot.QueueTargetedResponse(game.Seats[1], 2, new(game.Seats[0], commander));
                        cast = true;
                    }
                }
            },
        };
        var kambal = Profile(Card("Kambal, Consul of Allocation", "Legendary Creature — Human Advisor",
            "Whenever an opponent casts a noncreature spell, that player loses 2 life and you gain 2 life.", "{1}", 1)
            with
        { Power = "2", Toughness = "3" }).Library[0];
        game = Table(pilot, Pack(Island, kambal), Pack(Island, Unsummon));
        game.Seats[1].Life = 2;
        game.Run(default);

        Assert.True(cast);
        Assert.Equal(1, game.Seats[1].OwnTurns);
        Assert.Equal(["Upkeep", "Draw", "PrecombatMain", "BeginningOfCombat", "DeclareAttackers", "DeclareBlockers",
            "CombatDamage", "EndOfCombat", "PostcombatMain", "EndStep"], windows.Distinct());
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 36)]
    public void Run_DoubleStrike_DefenseAccountsForBothHits(bool bounce, int expectedLife)
    {
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        double? life = null;
        pilot = new GoldfishStackPilot
        {
            BeforePriority = seat =>
            {
                if (game.Turn == 5 && seat == 0 && pilot.CurrentStep == GoldfishStackPilot.TurnStep.EndOfCombat)
                {
                    life = game.Seats[1].Life;
                }
            },
        };
        var duelist = Body("Duelist", bounce ? 3 : 2, 1) with
        {
            OracleText = "Double strike",
            Toughness = 2,
            Effects = [new Effect(EffectKind.DoubleStrike, Trigger.Continuous, 1)],
        };
        var guard = Body("Guard", 2, 1) with { Toughness = 3 };
        game = Table(pilot, Pack(Island, duelist, bounce ? Body("Giant", 5, 0) : Blank), Pack(Island, bounce ? Unsummon : guard));
        game.Seats[1].Life = bounce ? 6 : 40;
        game.Run(default);

        Assert.Equal((double?)expectedLife, life);
    }

    [Fact]
    public void Run_PrintedInfect_RequiresMatchingCompiledAbility()
    {
        var infect = Body("Another infector", 10, 1) with
        {
            OracleText = "Infect",
            Effects = [new Effect(EffectKind.Infect, Trigger.Continuous, 1)],
        };
        var game = Table(new GoldfishStackPilot(), Pack(Island, infect));
        game.Run(default);
        Assert.Same(game.Seats[0], game.Winner);
        Assert.All(game.Seats.Skip(1), seat => Assert.Equal(10, seat.Poison));
        Assert.Throws<NotSupportedException>(() =>
            Table(new GoldfishStackPilot(), Pack(Island, infect with { Effects = [] })).Run(default));
        Assert.Throws<NotSupportedException>(() =>
            Table(new GoldfishStackPilot(), Pack(Island, infect with { OracleText = "Infect, vigilance" })).Run(default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Run_BounceShrinksScalingToken_PreservesGuardWithoutDoubleCounting(bool artifact)
    {
        var token = GoldfishScalingTokenTests.GnomeCard();
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        GoldfishPlayer.Permanent? guard = null;
        double? afterDamage = null;
        pilot = new GoldfishStackPilot
        {
            BeforePriority = seat =>
            {
                if (seat != 0 || game.Turn != 5)
                {
                    return;
                }
                var defender = game.Seats[1];
                if (pilot.CurrentStep == GoldfishStackPilot.TurnStep.PrecombatMain && guard is null)
                {
                    // Against 2 life the 5/5 and 2/2 require both answers unless bouncing
                    // the larger creature shrinks the token. This is true for either type.
                    var player = game.Seats[0].Player;
                    var giant = Body("Giant", 5, 1) with
                    {
                        Types = artifact ? CardType.Creature | CardType.Artifact : CardType.Creature,
                        Toughness = 5,
                    };
                    player.Board.Add(new(giant, -1, 1, false, false, 5, 1));
                    player.Board.Add(new(token, -1, 1, false, false, 0, 1) { ScalingController = player });
                    guard = new(Body("Guard", 1, 1) with { Toughness = 1 }, -1, 1, false, false, 1, 1);
                    defender.Player.Board.Add(guard);
                }
                if (pilot.CurrentStep == GoldfishStackPilot.TurnStep.CombatDamage && afterDamage is null)
                {
                    Assert.NotNull(guard);
                    Assert.Contains(guard, defender.Player.Board);
                    afterDamage = defender.Life;
                }
            },
        };
        game = Table(pilot, Pack(), Pack(Island, Unsummon));
        game.Seats[1].Life = 2;
        game.Run(default);

        Assert.Equal(1d, afterDamage);
    }

    private static GoldfishDeck Pack(params GoldfishCard[] cards) => Deck([Blank], cards);

    private static TableGame Table(GoldfishStackPilot pilot, GoldfishDeck first, GoldfishDeck? second = null) =>
        new([first, second ?? Pack(), Pack(), Pack()], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
}
