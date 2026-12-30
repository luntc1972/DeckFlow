using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Smothering Tithe uses each opponent's real draws and real payments.</summary>
public sealed class SmotheringTitheTests
{
    /// <summary>Verifies that the drawing opponent must fund each separate Tithe payment from their own mana.</summary>
    [Fact]
    public void Draw_TitheUsesDrawingOpponentsManaPerCard()
    {
        TableGame game = Setup();
        GoldfishPlayer owner = game.Seats[0].Player;
        owner.Resolve(1);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            Assert.Equal(0, owner.Mana.Treasure);
            owner.Draw(1);
            Assert.Equal(0, owner.Mana.Treasure);

            GoldfishPlayer drawing = game.Seats[1].Player;
            drawing.Mana.Float(new Mana(ManaColor.Red, 3));
            drawing.Draw(2);
            Assert.Equal(1, owner.Mana.Treasure);
            Assert.Equal(1, drawing.Mana.Available);
            Assert.Equal(0, game.Seats[2].Player.Mana.Available);

            drawing.Draw(1);
            Assert.Equal(2, owner.Mana.Treasure);
            Assert.Equal(1, drawing.Mana.Available);
        });
    }

    /// <summary>Verifies that a failed draw creates no Smothering Tithe event.</summary>
    [Fact]
    public void Draw_TitheDoesNotTriggerFromAnEmptyLibrary()
    {
        TableGame game = Setup();
        GoldfishPlayer owner = game.Seats[0].Player;
        owner.Resolve(1);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer drawing = game.Seats[1].Player;
            drawing.MillFromTop(drawing.Library.Length);
            drawing.Draw(1);
            Assert.Equal(TableLossCause.EmptyLibrary, game.Seats[1].Loss?.Cause);
            Assert.Equal(0, owner.Mana.Treasure);
        });
    }

    /// <summary>Builds a table fixture with Smothering Tithe and the opposing draw state.</summary>
    private static TableGame Setup()
    {
        GoldfishCard tithe = Profile(Card("Smothering Tithe", "Enchantment",
            "Whenever an opponent draws a card, that player may pay {2}. If the player doesn't, you create a Treasure token.", "{3}{W}", 4))
            .Library.Single(card => card.Name == "Smothering Tithe");
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [tithe]);
        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
    }
}
