using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks priority under rule 800.4j when the active seat leaves during its turn.</summary>
public sealed class GoldfishStackDepartureTests
{
    private static GoldfishCard Kambal => Profile(Card("Kambal, Consul of Allocation", "Legendary Creature — Human Advisor",
        "Whenever an opponent casts a noncreature spell, that player loses 2 life and you gain 2 life.", "{1}", 1)
        with
    { Power = "2", Toughness = "3" }).Library[0];

    [Fact]
    public void Run_KambalEliminatesActiveCaster_PassesMainPhaseOnlyOnce()
    {
        var study = Profile(Card("Rhystic Study", "Enchantment",
            "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}.", "{1}{U}", 2)).Library[0];
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        var passes = new List<int>();
        pilot = new GoldfishStackPilot
        {
            BeforePriority = seat =>
            {
                if (game.Turn == 5 && game.Seats[0].Loss is not null && pilot.Depth == 0
                    && pilot.CurrentStep is null or GoldfishStackPilot.TurnStep.PrecombatMain)
                {
                    passes.Add(seat);
                }
            },
        };
        var first = Deck([Blank], [Island, Island, study]);
        game = new TableGame([first, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [Island, Kambal])],
            7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Seats[0].Life = 2;

        game.Run(default);

        Assert.Equal(2, game.Seats[0].OwnTurns);
        Assert.NotNull(game.Seats[0].Loss);
        Assert.Equal([1, 2, 3], passes);
    }

    [Theory]
    [InlineData("Upkeep", false, "Draw PrecombatMain BeginningOfCombat DeclareAttackers EndOfCombat PostcombatMain EndStep")]
    [InlineData("Draw", false, "PrecombatMain BeginningOfCombat DeclareAttackers EndOfCombat PostcombatMain EndStep")]
    [InlineData("PrecombatMain", false, "BeginningOfCombat DeclareAttackers EndOfCombat PostcombatMain EndStep")]
    [InlineData("BeginningOfCombat", false, "DeclareAttackers EndOfCombat PostcombatMain EndStep")]
    [InlineData("DeclareAttackers", false, "DeclareBlockers CombatDamage EndOfCombat PostcombatMain EndStep")]
    [InlineData("DeclareBlockers", false, "CombatDamage EndOfCombat PostcombatMain EndStep")]
    [InlineData("DeclareBlockers", true, "FirstStrikeDamage CombatDamage EndOfCombat PostcombatMain EndStep")]
    [InlineData("FirstStrikeDamage", false, "CombatDamage EndOfCombat PostcombatMain EndStep")]
    [InlineData("CombatDamage", false, "EndOfCombat PostcombatMain EndStep")]
    [InlineData("EndOfCombat", false, "PostcombatMain EndStep")]
    [InlineData("PostcombatMain", false, "EndStep")]
    public void Run_ActiveSeatLeavesDuringTurn_SurvivorsReceiveRemainingPriority(string step, bool blocked, string remaining)
    {
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        var observed = new List<(string Step, int Seat)>();
        bool cast = false;
        pilot = new GoldfishStackPilot
        {
            BeforePriority = seat =>
            {
                if (game.Turn != 5 || pilot.CurrentStep is not { } window)
                {
                    return;
                }
                if (!cast && seat == 0 && window.ToString() == step)
                {
                    var target = Assert.Single(game.Seats[3].Player.Board, p => p.Creature);
                    pilot.QueueTargetedResponse(game.Seats[0], 3, new(game.Seats[3], target));
                    cast = true;
                }
                if (game.Seats[0].Loss is not null && window.ToString() != step)
                {
                    observed.Add((window.ToString(), seat));
                }
            },
        };
        var attacker = Body("Duelist", 4, 1) with
        {
            OracleText = "Double strike",
            Effects = [new Effect(EffectKind.DoubleStrike, Trigger.Continuous, 1)],
        };
        var first = Deck([Blank], [Island, attacker, Interaction("Return target creature to its owner's hand.")]);
        // Outrank Kambal in the attack policy when the guard can prevent lethal.
        var guard = Body("Guard", 3, 1) with { OracleText = "First strike" };
        var second = Deck([Blank], [Island, blocked ? guard : Blank]);
        game = new TableGame([first, second, Deck([Blank], []), Deck([Blank], [Island, Kambal])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Seats[0].Life = 2;
        if (blocked)
        {
            game.Seats[1].Life = 4;
        }

        game.Run(default);

        Assert.True(cast);
        Assert.Equal(2, game.Seats[0].OwnTurns);
        Assert.NotNull(game.Seats[0].Loss);
        Assert.Equal(remaining.Split(' ').SelectMany(name => new[] { (name, 1), (name, 2), (name, 3) }), observed);
    }
}
