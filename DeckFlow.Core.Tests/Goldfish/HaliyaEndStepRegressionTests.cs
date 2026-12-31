using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishStationTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class HaliyaEndStepRegressionTests
{
    private static readonly GoldfishCard Haliya = Profile(Card("Haliya, Guided by Light",
        "Legendary Creature — Human Soldier",
        "Whenever Haliya or another creature or artifact you control enters, you gain 1 life.\n"
        + "At the beginning of your end step, draw a card if you've gained 3 or more life this turn.\n"
        + "Warp {W} (You may cast this card from your hand for its warp cost. Exile this creature at the beginning "
        + "of the next end step, then you may cast it from exile on a later turn.)", "{2}{W}", 3) with
    {
        Power = "3",
        Toughness = "3",
        Keywords = ["Warp"],
    }).Library.Single(card => card.Name == "Haliya, Guided by Light");

    /// <summary>Haliya draws at the end step only after gaining at least three life in a one-deck game.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 0)]
    [InlineData(3, 1)]
    public void EndStep_HaliyaInOneDeckGame_ChecksLifeGained(int gained, int endStepCards)
    {
        var player = Player(Haliya);
        player.Open();
        Assert.True(player.Hand.Remove(1));
        // Haliya is already in play when the measured turn starts.
        Add(player, Haliya);
        player.BeginTriggerTurn();
        player.StartOwnTurn();
        double startingLife = player.Driver.Life;

        player.GainLife(gained);

        Assert.Equal(startingLife + gained, player.Driver.Life);
        CheckEndStepDraw(player, endStepCards);
    }

    /// <summary>Haliya draws at a four-deck table only on the turn when three life was gained.</summary>
    [Fact]
    public void EndStep_HaliyaAtFourDeckTable_DrawsOnlyOnTurnWithLifeGain()
    {
        var decks = Create();
        decks[2] = Deck([Blank], [Haliya]);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript
        {
            KeepOpeningHand = true,
            KeepDeckOrder = true,
        });
        Assert.Equal(4, game.Seats.Length);

        bool checkedEndStep = false;
        bool checkedFollowingEndStep = false;
        game.Run(default, seat =>
        {
            if (seat != game.Seats[2])
            {
                return;
            }

            var player = seat.Player;
            if (seat.OwnTurns == 2)
            {
                Assert.Single(player.Board, permanent => permanent.Card == Haliya);
                CheckEndStepDraw(player, 0, startingHandSize: 7);
                checkedFollowingEndStep = true;
                return;
            }

            if (game.Turn != 1)
            {
                return;
            }

            double startingLife = player.Driver.Life;
            Assert.True(player.Cast(1, free: true));
            Assert.Single(player.Board, permanent => permanent.Card == Haliya);
            int entryLife = (int)(player.Driver.Life - startingLife);
            Assert.InRange(entryLife, 0, 1);

            player.GainLife(3 - entryLife);

            Assert.Equal(startingLife + 3, player.Driver.Life);
            CheckEndStepDraw(player, 1);
            checkedEndStep = true;
        });
        Assert.True(checkedEndStep);
        Assert.True(checkedFollowingEndStep);
    }

    /// <summary>Runs the normal turn phases and accounts for the regular draw before the end step.</summary>
    private static void CheckEndStepDraw(GoldfishPlayer player, int endStepCards, int startingHandSize = 6)
    {
        double lifeBefore = player.Driver.Life;
        int handSize = player.Hand.Count;
        int librarySize = player.Library.Length;
        Assert.Equal(startingHandSize, handSize);
        Assert.True(librarySize >= 3);

        player.PlayOwnTurn();

        Assert.Equal(lifeBefore, player.Driver.Life);
        Assert.Equal(librarySize - 1 - endStepCards, player.Library.Length);
        Assert.Equal(handSize + 1 + endStepCards, player.Hand.Count);
    }
}
