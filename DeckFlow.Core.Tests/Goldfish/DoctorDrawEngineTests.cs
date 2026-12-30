using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Native draw events for legendary casts and token batches.</summary>
public sealed class DoctorDrawEngineTests
{
    private static readonly GoldfishCard Reki = ReadCard("Reki, the History of Kamigawa", "Legendary Creature",
        "Whenever you cast a legendary spell, draw a card.", "{2}{G}", 3);
    private static readonly GoldfishCard Reed = ReadCard("Mister Fantastic, Reed Richards", "Legendary Creature",
        "Reach\nWhenever one or more tokens you control enter, you may draw a card.", "{2}{G}{W}{U}", 5);

    [Fact]
    public void Cast_RekiDrawsOnPaidLegendarySpellEvenWhenCountered()
    {
        GoldfishCard regular = ReadCard("Ordinary spell", "Creature", "", "{0}", 0);
        GoldfishCard legendary = ReadCard("Legendary spell", "Legendary Creature", "", "{5}", 5);
        GoldfishCard answer = ReadCard("Answer", "Instant", "Counter target spell.", "{1}", 1);
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Reki, regular, legendary]);
        decks[1] = Deck([Blank], [answer, Land]);
        TableGame game = Start(decks);

        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = seat.Player;
            player.Resolve(1);
            int remaining = player.Library.Length;
            player.Hand.Add(2);
            Assert.True(player.Cast(2, free: true));
            Assert.Equal(remaining, player.Library.Length);

            GoldfishPlayer defender = game.Seats[1].Player;
            defender.Hand.Clear();
            defender.Hand.Add(1);
            defender.EnterLand(2);
            player.Hand.Add(3);
            player.Mana.Float(new Mana(ManaColor.Colorless, 5));
            Assert.True(player.Mana.Pay(player.CostToPay(3, out int tax), tax));
            Assert.False(player.Cast(3));
            Assert.Empty(defender.Hand);
            Assert.Equal(remaining - 1, player.Library.Length);
        });
    }

    [Fact]
    public void TokensEnter_ReedDrawsOnceForEachReplacementBatchOrCreatureBatch()
    {
        GoldfishCard manufactor = ReadCard("Academy Manufactor", "Artifact Creature",
            "If you would create a Clue, Food, or Treasure token, instead create one of each.", "{3}", 3);
        GoldfishCard creatures = ReadCard("Token spell", "Sorcery", "Create two 1/1 green Elf creature tokens.", "{2}{G}", 3);
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Reed, manufactor, creatures]);
        TableGame game = Start(decks);

        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = seat.Player;
            player.Resolve(1);
            player.Resolve(2);
            int remaining = player.Library.Length;
            player.MakeTokens(GoldfishTokenType.Food, 2, tapped: true);
            Assert.Equal(2, player.ResourceTokenCount(GoldfishTokenType.Food));
            Assert.Equal(2, player.ResourceTokenCount(GoldfishTokenType.Clue));
            Assert.Equal(2, player.ResourceTokenCount(GoldfishTokenType.Treasure));
            Assert.Equal(remaining - 1, player.Library.Length);

            player.Resolve(3);
            Assert.Equal(remaining - 2, player.Library.Length);

            game.Seats[1].Player.MakeTokens(GoldfishTokenType.Food, 1);
            Assert.Equal(remaining - 2, player.Library.Length);
        });
    }

    [Fact]
    public void TokensEnter_ReedDeclinesOptionalDrawFromEmptyLibrary()
    {
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Reed]);
        TableGame game = Start(decks);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = seat.Player;
            player.Resolve(1);
            player.MillFromTop(player.Library.Length);
            player.MakeTokens(GoldfishTokenType.Food, 1);
            Assert.Null(seat.Loss);
            Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Food));
        });
    }

    private static TableGame Start(GoldfishDeck[] decks) =>
        new(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });

    private static GoldfishCard ReadCard(string name, string type, string text, string cost, int value) =>
        Profile(Card(name, type, text, cost, value)).Library.Single(card => card.Name == name);
}
