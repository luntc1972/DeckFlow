using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks priority under rule 800.4j when the active seat leaves during combat.</summary>
public sealed class GoldfishStackDepartureTests
{
    [Theory]
    [InlineData("BeginningOfCombat", false, "DeclareAttackers EndOfCombat")]
    [InlineData("DeclareAttackers", false, "DeclareBlockers CombatDamage EndOfCombat")]
    [InlineData("DeclareBlockers", false, "CombatDamage EndOfCombat")]
    [InlineData("DeclareBlockers", true, "FirstStrikeDamage CombatDamage EndOfCombat")]
    [InlineData("FirstStrikeDamage", false, "CombatDamage EndOfCombat")]
    [InlineData("CombatDamage", false, "EndOfCombat")]
    public void Run_ActiveSeatLeavesDuringCombat_SurvivorsReceiveRemainingPriority(string step, bool blocked, string remaining)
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
        var kambal = Profile(Card("Kambal, Consul of Allocation", "Legendary Creature — Human Advisor",
            "Whenever an opponent casts a noncreature spell, that player loses 2 life and you gain 2 life.", "{1}", 1)
            with
        { Power = "2", Toughness = "3" }).Library[0];
        var first = Deck([Blank], [Island, attacker, Interaction("Return target creature to its owner's hand.")]);
        // Outrank Kambal in the attack policy when the guard can prevent lethal.
        var guard = Body("Guard", 3, 1) with { OracleText = "First strike" };
        var second = Deck([Blank], [Island, blocked ? guard : Blank]);
        game = new TableGame([first, second, Deck([Blank], []), Deck([Blank], [Island, kambal])], 7, 0, [0, 1, 2, 3],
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
