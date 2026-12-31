using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Copies a live counter through a paid Twincast. Only the two original responses are cast.</summary>
public sealed class GoldfishStackCopyTests
{
    private static GoldfishCard Study => Profile(Card("Rhystic Study", "Enchantment",
        "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}.", "{2}{U}", 3)).Library[0];

    private static GoldfishCard Twincast => Profile(Card("Twincast", "Instant",
        "Copy target instant or sorcery spell. You may choose new targets for the copy.", "{U}{U}", 2)).Library[0];

    private static GoldfishCard Counter => Interaction("Counter target spell.");

    [Theory]
    [InlineData(null, false)]
    [InlineData(3, true)]
    [InlineData(2, false)]
    public void Cast_TwincastOnCounter_CreatesDistinctUncastFrame(int? proposedTarget, bool originalCountered)
    {
        // The three physical casts each produce a Study trigger, taking IDs 2, 4 and 6.
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 1), new StackAnswer(2, 1, 3))
        {
            RecordTrace = true,
            ChooseCopyTarget = (controller, originalTarget) =>
            {
                Assert.Equal(2, controller);
                Assert.Equal(1, originalTarget);
                return proposedTarget;
            },
        };
        var game = CreateGame(pilot, Pack(Study));
        Run(game, active =>
        {
            var observer = game.Seats[3].Player;
            Assert.True(observer.Hand.Remove(1));
            observer.Resolve(1);
            int before = observer.Hand.Count;

            Assert.Equal(originalCountered, active.Player.Cast(1, free: true));

            Assert.Equal(originalCountered ? StackOutcome.Resolved : StackOutcome.Countered, pilot.RootOutcome);
            Assert.Equal(originalCountered ? StackOutcome.Countered : StackOutcome.AllTargetsIllegal, pilot.Outcome(3));
            Assert.Equal(StackOutcome.Resolved, pilot.Outcome(5));
            Assert.Equal(StackOutcome.Resolved, pilot.Outcome(7));
            Assert.Equal(before + 3, observer.Hand.Count);
            Assert.Equal(3, pilot.Trace.Count(line => line.StartsWith("Commit ", StringComparison.Ordinal)));
            Assert.Single(pilot.Trace, line => line.StartsWith("Copy ", StringComparison.Ordinal));
            var copier = game.Seats[2];
            Assert.Equal(1, copier.Player.SpellsCastThisTurn);
            Assert.Equal(0, copier.CounterspellsUsed);
            Assert.Equal(1, Assert.Single(copier.Player.Graveyard));
            Assert.Equal(1, Assert.Single(game.Seats[1].Player.Graveyard));
            Assert.Equal(2, copier.Player.Board.Count(land => land.Land && land.Tapped));
            Assert.Equal(0, pilot.LegacyDispatchAttempts);
            Assert.Equal(0, pilot.Depth);
        });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Cast_TwincastTargetsCreatureOrTriggeredAbility_RejectsBeforePayment(int target)
    {
        var pilot = new GoldfishStackPilot(new StackAnswer(2, 1, target));
        var game = CreateGame(pilot, Pack(Study));
        Run(game, active =>
        {
            var observer = game.Seats[3].Player;
            Assert.True(observer.Hand.Remove(1));
            observer.Resolve(1);

            Assert.True(active.Player.Cast(1, free: true));

            var copier = game.Seats[2].Player;
            Assert.Contains(1, copier.Hand);
            Assert.Equal(0, copier.SpellsCastThisTurn);
            Assert.All(copier.Board, land => Assert.False(land.Tapped));
        });
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void Cast_ThirdSeatCountersOriginalOrTwincast_NoCopyResolves(int target, bool originalCountered)
    {
        var pilot = new GoldfishStackPilot(new StackAnswer(1, 1, 1), new StackAnswer(2, 1, 2), new StackAnswer(3, 1, target))
        {
            RecordTrace = true,
        };
        var game = CreateGame(pilot, Pack(Counter, Island));
        Run(game, active =>
        {
            PlayIslands(game.Seats[3].Player, 1);

            Assert.Equal(originalCountered, active.Player.Cast(1, free: true));

            Assert.Equal(originalCountered ? StackOutcome.AllTargetsIllegal : StackOutcome.Countered, pilot.Outcome(3));
            Assert.Equal(StackOutcome.Resolved, pilot.Outcome(4));
            Assert.DoesNotContain(pilot.Trace, line => line.StartsWith("Copy ", StringComparison.Ordinal));
            Assert.Equal(1, Assert.Single(game.Seats[2].Player.Graveyard));
            Assert.Equal(0, pilot.Depth);
        });
    }

    private static GoldfishDeck Pack(params GoldfishCard[] cards) => Deck([Blank], cards);

    private static TableGame CreateGame(GoldfishStackPilot pilot, GoldfishDeck last) => new(
        [Pack(Body("Beast", 2, 5)), Pack(Counter, Island), Pack(Twincast, Island, Island), last],
        7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);

    private static void Run(TableGame game, Action<TableGame.Seat> act)
    {
        bool played = false;
        game.Run(CancellationToken.None, active =>
        {
            if (game.Turn == 1)
            {
                PlayIslands(game.Seats[1].Player, 1);
                PlayIslands(game.Seats[2].Player, 2);
                act(active);
                played = true;
            }
        });
        Assert.True(played);
    }

    private static void PlayIslands(GoldfishPlayer player, int count)
    {
        for (int id = 2; id < 2 + count; id++)
        {
            Assert.True(player.Hand.Remove(id));
            player.EnterLand(id, forceTapped: false);
        }
    }
}
