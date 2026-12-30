using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Tests the Ghost Counsel life and card engine in the table pilot.</summary>
public sealed class GhostCounselTests
{
    private static readonly GoldfishCard Niv = GoldfishCardProfilerTests.Profile(GoldfishCardProfilerTests.Card(
        "Niv-Mizzet, Ghost Counsel", "Legendary Creature — Spirit Dragon",
        "Flying\nWhenever you gain life, you may pay that much life. If you do, draw that many cards."
            + "\n{T}: Each opponent loses 1 life and you gain 1 life.", "{2}{W}{W}{B}{B}", 6))
        .Library.Single(card => card.Name == "Niv-Mizzet, Ghost Counsel");

    /// <summary>Verifies that Niv taps only after summoning sickness and that the resulting life gain can buy a draw.</summary>
    [Fact]
    public void Activate_GhostCounselTapsAfterSummoningSickness_DrainsAndDraws()
    {
        TableGame game = CreateGame();
        bool activated = false;
        game.Run(default, active =>
        {
            if (active.Position != 0)
            {
                return;
            }

            GoldfishPlayer player = active.Player;
            if (active.OwnTurns == 1)
            {
                player.Resolve(0);
                player.Policy.Activate();
                Assert.False(Assert.Single(player.Board).Tapped);
                Assert.All(game.Seats, seat => Assert.Equal(40, seat.Life));
            }
            else if (active.OwnTurns == 2)
            {
                int hand = player.Hand.Count;
                player.Policy.Activate();
                Assert.True(Assert.Single(player.Board).Tapped);
                Assert.Equal(40, active.Life);
                Assert.Equal(hand + 1, player.Hand.Count);
                Assert.All(game.Seats.Where(seat => seat != active), seat => Assert.Equal(39, seat.Life));
                activated = true;
            }
        });

        Assert.True(activated);
        Assert.Equal(GoldfishCardStatus.Full, Niv.ReadingStatus);
    }

    /// <summary>Verifies that Niv spends the gained life only when the pilot can complete the optional draw.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GainLife_GhostCounselPaysForCardsOnlyWhenItCanDraw(bool libraryEmpty)
    {
        TableGame game = CreateGame();
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = active.Player;
            player.Resolve(0);
            if (libraryEmpty)
            {
                player.MillFromTop(player.Library.Length);
            }

            int before = player.Hand.Count;
            player.GainLife(3);

            Assert.Equal(libraryEmpty ? 43 : 40, active.Life);
            Assert.Equal(before + (libraryEmpty ? 0 : 3), player.Hand.Count);
            Assert.Null(active.Loss);
        });
    }

    /// <summary>Builds the table fixture with Ghost Counsel and the requested draw capacity.</summary>
    private static TableGame CreateGame()
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Niv], []);
        return new TableGame(decks, 19, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
    }
}
