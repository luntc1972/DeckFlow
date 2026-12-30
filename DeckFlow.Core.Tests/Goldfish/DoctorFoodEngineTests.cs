using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Native Food production and replacement preserve token identity and batch boundaries.</summary>
public sealed class DoctorFoodEngineTests
{
    private static readonly GoldfishCard Bilbo = ReadCard("Bilbo, Fellow Conspirator", "Legendary Creature",
        "If you would create a Food token, instead create a Food token and a Treasure token.");
    private static readonly GoldfishCard Samwise = ReadCard("Samwise Gamgee", "Legendary Creature",
        "Whenever another nontoken creature you control enters, create a Food token.\nSacrifice three Foods: Return target historic card from your graveyard to your hand.");
    private static readonly GoldfishCard Manufactor = ReadCard("Academy Manufactor", "Artifact Creature",
        "If you would create a Clue, Food, or Treasure token, instead create one of each.");
    private static readonly GoldfishCard Reed = ReadCard("Mister Fantastic, Reed Richards", "Legendary Creature",
        "Reach\nWhenever one or more tokens you control enter, you may draw a card.");

    /// <summary>Verifies that Bilbo adds a tapped Treasure for each Food created in the batch.</summary>
    [Fact]
    public void MakeTokens_BilboAddsOneTappedTreasurePerFoodWithinTheSameBatch()
    {
        TableGame game = Setup(Bilbo, Reed);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = seat.Player;
            player.Resolve(1);
            player.Resolve(2);
            int cards = player.Library.Length;
            player.MakeTokens(GoldfishTokenType.Food, 2, tapped: true);
            Assert.Equal(2, player.ResourceTokenCount(GoldfishTokenType.Food));
            Assert.Equal(2, player.ResourceTokenCount(GoldfishTokenType.Treasure));
            Assert.Equal(0, player.Mana.Treasure);
            Assert.Equal(cards - 1, player.Library.Length);

            player.MakeTokens(GoldfishTokenType.Treasure, 1);
            Assert.Equal(2, player.ResourceTokenCount(GoldfishTokenType.Food));
            Assert.Equal(3, player.ResourceTokenCount(GoldfishTokenType.Treasure));
            Assert.Equal(1, player.Mana.Treasure);

            player.Remove(player.Board.Single(piece => piece.Id == 1));
            player.MakeTokens(GoldfishTokenType.Food, 1);
            Assert.Equal(3, player.ResourceTokenCount(GoldfishTokenType.Food));
            Assert.Equal(3, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        });
    }

    /// <summary>Verifies that the fixture applies Academy Manufactor before Bilbo when modifying token creation.</summary>
    [Fact]
    public void MakeTokens_WithManufactorAndBilbo_AppliesManufactorBeforeBilbo()
    {
        TableGame game = Setup(Bilbo, Manufactor);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = seat.Player;
            player.Resolve(1);
            player.Resolve(2);
            player.MakeTokens(GoldfishTokenType.Food, 1);
            Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Clue));
            Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Food));
            Assert.Equal(2, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        });
    }

    /// <summary>Verifies that Samwise makes Food for eligible nontoken creature entries and excludes its own entry.</summary>
    [Fact]
    public void Resolve_SamwiseMakesFoodOnlyForOtherOwnedNontokenCreatures()
    {
        TableGame game = Setup(Samwise, Bilbo, ReadCard("Spell", "Sorcery", "Create two 1/1 green Elf creature tokens."));
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = seat.Player;
            player.Resolve(1);
            Assert.Equal(0, player.ResourceTokenCount(GoldfishTokenType.Food));
            var opponent = game.Seats[1].Player;
            TableTestDecks.AddCreature(game.Seats[1], TableTestDecks.Creature("Rival", 2));
            opponent.CreatureEntered(opponent.Board[^1]);
            player.Resolve(3);
            Assert.Equal(0, player.ResourceTokenCount(GoldfishTokenType.Food));

            player.Resolve(2);
            Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Food));
            Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Treasure));
            Assert.Equal(GoldfishCardStatus.Partial, Samwise.ReadingStatus);
        });
    }

    /// <summary>Starts the pilot that exercises the Food replacement effects.</summary>
    private static TableGame Setup(params GoldfishCard[] cards)
    {
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], cards);
        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
    }

    /// <summary>Profiles the specified card for a Doctor Food-engine fixture.</summary>
    private static GoldfishCard ReadCard(string name, string type, string oracle) =>
        Profile(Card(name, type, oracle, "{2}", 2)).Library.Single(card => card.Name == name);
}
