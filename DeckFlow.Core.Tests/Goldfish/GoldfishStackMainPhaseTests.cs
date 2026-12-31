using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishStackPilot;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Ordinary actions after the table responds to the active player's pass.</summary>
public sealed class GoldfishStackMainPhaseTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Run_StudyDrawsLandDuringResponse_UsesOnlyRemainingLandPlay(bool afterCombat, bool usedLand)
    {
        var study = Profile(Card("Rhystic Study", "Enchantment",
            "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}.", "{U}", 1)).Library[0];
        GoldfishCard[] opening = [Island, study, Body("Crew", 2, 0), Blank, Blank, Blank, Blank, Blank, usedLand ? Island : Blank, Island];
        AfterBounce(opening, afterCombat, player =>
        {
            Assert.Equal(2, player.Board.Count(p => p.Land));
            Assert.Equal(usedLand, player.Hand.Contains(10));
            Assert.Equal(!usedLand, player.Board.Any(p => p.Id == 10));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Run_RecastCrewAfterResponse_StationsBeforePhaseEnds(bool afterCombat)
    {
        var ship = SpockCardModelTests.Seriema with { CastingCost = Spell("Fixture", 1).CastingCost, ManaValue = 1 };
        AfterBounce([Island, ship, Body("Crew", 3, 0)], afterCombat, player =>
        {
            Assert.True(Assert.Single(player.Board, p => p.Card.Name == "Crew").Tapped);
            Assert.Equal(6, Assert.Single(player.Board, p => p.Id == 2).Charge);
        });
    }

    [Fact]
    public void Run_CrewBouncedInResponseToStation_CanRecastBeforeCombat()
    {
        var ship = SpockCardModelTests.Seriema with { CastingCost = Spell("Fixture", 1).CastingCost, ManaValue = 1 };
        var caster = Deck([Blank], [Island, Interaction("Return target creature to its owner's hand.")]);
        var active = Deck([Blank], [Island, ship, Body("Crew", 3, 0)]);
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        bool cast = false;
        bool observed = false;
        pilot = new GoldfishStackPilot
        {
            BeforePriority = seat =>
            {
                if (game.Turn != 2)
                {
                    return;
                }

                var owner = game.Seats[1];
                if (!cast && seat == 0 && pilot.Depth == 1
                    && owner.Player.Board.FirstOrDefault(p => p.Card.Name == "Crew" && p.Tapped) is { } crew)
                {
                    pilot.QueueTargetedResponse(game.Seats[0], 2, new Aim(owner, crew));
                    cast = true;
                }
                if (!observed && seat == 1 && pilot.CurrentStep == TurnStep.BeginningOfCombat)
                {
                    Assert.True(cast);
                    Assert.Equal(6, Assert.Single(owner.Player.Board, p => p.Id == 2).Charge);
                    Assert.True(Assert.Single(owner.Player.Board, p => p.Card.Name == "Crew").Tapped);
                    observed = true;
                }
            },
        };
        game = new TableGame([caster, active, Deck([Blank], []), Deck([Blank], [])],
            7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default);

        Assert.True(observed);
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Run_CardDrawnDuringCombat_ReconsidersLegalMainPhasePlays(bool drawLand, bool usedLand)
    {
        var source = Body("Scout", 1, 0) with { Effects = [new Effect(EffectKind.Draw, Trigger.CombatStart, 1)] };
        var drawn = drawLand ? Island : Body("Reinforcements", 2, 1);
        GoldfishCard[] opening = [source, !drawLand || usedLand ? Island : Blank, Blank, Blank, Blank, Blank, Blank, Blank, drawn, Blank];
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        bool observed = false;
        pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = seat =>
            {
                if (game.Turn == 1 && seat == 0 && pilot.CurrentStep == TurnStep.EndStep)
                {
                    var player = game.Seats[0].Player;
                    Assert.True(player.Hand.Contains(9) || player.Board.Any(p => p.Id == 9));
                    Assert.Equal(!usedLand, player.Board.Any(p => p.Id == 9));
                    Assert.Single(player.Board, p => p.Land);
                    observed = true;
                }
            },
        };
        game = new TableGame([Deck([Blank], opening), Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])],
            7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default);

        Assert.True(observed);
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }

    private static void AfterBounce(GoldfishCard[] opening, bool afterCombat, Action<GoldfishPlayer> check)
    {
        var main = afterCombat ? TurnStep.PostcombatMain : TurnStep.PrecombatMain;
        var next = afterCombat ? TurnStep.EndStep : TurnStep.BeginningOfCombat;
        TableGame game = null!;
        GoldfishStackPilot pilot = null!;
        bool cast = false;
        bool observed = false;
        pilot = new GoldfishStackPilot
        {
            BeforePriority = seat =>
            {
                if (game.Turn != 5)
                {
                    return;
                }
                var active = game.Seats[0];
                if (!cast && seat == 1 && pilot.CurrentStep == main)
                {
                    var crew = Assert.Single(active.Player.Board, p => p.Card.Name == "Crew");
                    pilot.QueueTargetedResponse(game.Seats[1], 2, new Aim(active, crew));
                    cast = true;
                }
                if (!observed && seat == 0 && pilot.CurrentStep == next)
                {
                    Assert.True(cast);
                    Assert.Contains(active.Player.Board, p => p.Card.Name == "Crew" && p.Entered == game.Turn);
                    check(active.Player);
                    observed = true;
                }
            },
        };
        var caster = Deck([Blank], [Island, Interaction("Return target creature to its owner's hand.")]);
        game = new TableGame([Deck([Blank], opening), caster, Deck([Blank], []), Deck([Blank], [])],
            7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default);

        Assert.True(observed);
        Assert.Equal(0, pilot.UnusedAnswers);
        Assert.Equal(0, pilot.LegacyDispatchAttempts);
    }
}
