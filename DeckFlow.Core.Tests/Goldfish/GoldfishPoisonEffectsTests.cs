using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises native poison effects and their table loss attribution.</summary>
public sealed class GoldfishPoisonEffectsTests
{
    private static readonly GoldfishCard Prologue = Assert.Single(GoldfishCardProfilerTests.Profile(
        GoldfishCardProfilerTests.Card("Prologue to Phyresis", "Instant",
            "Each opponent gets a poison counter.\nDraw a card.", "{1}{U}", 2)).Library, card => card.Name == "Prologue to Phyresis");

    /// <summary>Prologue seeds living opponents, credits lethal poison and resolves its draw.</summary>
    [Fact]
    public void Resolve_ProloguePoisonsLivingOpponentsAndDraws()
    {
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Prologue]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], Script());
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            active.Poison = 4;
            game.Seats[1].Poison = 9;
            game.Seats[2].Poison = 2;
            game.Seats[2].Loss = new TableLoss(TableLossCause.EmptyLibrary, null, 1);
            int hand = active.Player.Hand.Count;

            active.Player.Resolve(1);

            Assert.Equal(hand + 1, active.Player.Hand.Count);
            Assert.Equal(4, active.Poison);
            Assert.Equal(10, game.Seats[1].Poison);
            Assert.Equal(TableLossCause.Poison, game.Seats[1].Loss?.Cause);
            Assert.Equal(active.Position, game.Seats[1].Loss?.ResponsibleSeat);
            Assert.Equal(2, game.Seats[2].Poison);
            Assert.Equal(1, game.Seats[3].Poison);
        });
    }

    /// <summary>The same spell completes its draw even if its poison will defeat every solo rival.</summary>
    [Fact]
    public void Resolve_PrologueDrawsBeforeLethalSoloPoisonEndsGame()
    {
        var game = new GoldfishGame(Deck([Blank], [Prologue]), PodProfile.ForBracket(3), 1, 0, new GoldfishStatistics(), Script());
        GoldfishPlayer player = game.Player!;
        player.Open();
        foreach (GoldfishRival rival in game.Rivals)
        {
            rival.Poison = 9;
        }

        int hand = player.Hand.Count;

        player.Resolve(1);

        Assert.Equal(hand + 1, player.Hand.Count);
        Assert.True(game.Finished);
        Assert.All(game.Rivals, rival => Assert.Equal(10, rival.Poison));
    }

    /// <summary>Constructs the scripted opening used by the poison fixtures.</summary>
    private static GoldfishScript Script() => new() { KeepDeckOrder = true, KeepOpeningHand = true };
}
