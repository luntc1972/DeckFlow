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

    /// <summary>Verifies that Reki draws for a paid legendary cast even if an opponent counters the spell.</summary>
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

    /// <summary>Verifies that Reed counts each resource replacement or creature-token batch as one entry event.</summary>
    [Fact]
    public void TokensEnter_ReedDrawsOnceForEachReplacementBatchOrCreatureBatch()
    {
        GoldfishCard manufactor = ReadCard("Academy Manufactor", "Artifact Creature",
            "If you would create a Clue, Food, or Treasure token, instead create one of each.", "{3}", 3);
        GoldfishCard creatures = ReadCard("Token spell", "Sorcery", "Create two 1/1 green Elf creature tokens.", "{2}{G}", 3);
        GoldfishCard took = ReadCard("Peregrin Took", "Legendary Creature",
            "If one or more tokens would be created under your control, those tokens plus an additional Food token are created instead."
                + "\nSacrifice three Foods: Draw a card.", "{2}{G}", 3);
        GoldfishCard vending = ReadCard("Nuka-Cola Vending Machine", "Artifact",
            "{1}, {T}: Create a Food token.\nWhenever you sacrifice a Food, create a tapped Treasure token.", "{3}", 3);
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Reed, manufactor, creatures, took, vending]);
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

            player.Resolve(4);
            player.Resolve(3);
            Assert.Equal(remaining - 3, player.Library.Length);
            Assert.Equal(3, player.ResourceTokenCount(GoldfishTokenType.Food));

            player.Resolve(5);
            player.MillFromTop(player.Library.Length - 1);
            player.Policy.Activate();
            Assert.Empty(player.Library.ToArray());
            Assert.Null(seat.Loss);
        });
    }

    /// <summary>Verifies that Lonis investigates separately for each counter and rechecks the updated battlefield.</summary>
    [Theory]
    [InlineData(false, false, 4, 0, 0)]
    [InlineData(true, false, 4, 4, 0)]
    [InlineData(true, true, 8, 8, 8)]
    public void AddedLonisCounters_InvestigatesSeparatelyAndRefreshesAfterBoardChanges(
        bool withTook, bool withManufactor, int clues, int food, int treasures)
    {
        GoldfishCard lonis = ReadCard("Lonis, Genetics Expert", "Legendary Creature",
            "Evolve"
                + "\nWhenever one or more +1/+1 counters are put on Lonis, investigate that many times."
                + "\nWhenever you sacrifice a Clue, put a +1/+1 counter on another target creature you control.", "{1}{G}{U}", 3);
        GoldfishCard took = ReadCard("Peregrin Took", "Legendary Creature",
            "If one or more tokens would be created under your control, those tokens plus an additional Food token are created instead."
                + "\nSacrifice three Foods: Draw a card.", "{2}{G}", 3);
        GoldfishCard manufactor = ReadCard("Academy Manufactor", "Artifact Creature",
            "If you would create a Clue, Food, or Treasure token, instead create one of each.", "{3}", 3);
        GoldfishCard altar = ReadCard("Altar of the Brood", "Artifact",
            "Whenever another permanent you control enters, each opponent mills a card.", "{1}", 1);
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [lonis, Reed, took, manufactor, altar]);
        TableGame game = Start(decks);

        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = seat.Player;
            player.Resolve(2);
            if (withTook)
            {
                player.Resolve(3);
            }

            if (withManufactor)
            {
                player.Resolve(4);
            }

            player.Resolve(5);
            player.Resolve(1);
            GoldfishPlayer.Permanent source = Assert.Single(player.Board, piece => piece.Id == 1);
            int remaining = player.Library.Length;
            int opponentRemaining = game.Seats[1].Player.Library.Length;

            GoldfishEffects.AddPowerCounters(player, source, 4);

            Assert.Equal(clues, player.ResourceTokenCount(GoldfishTokenType.Clue));
            Assert.Equal(food, player.ResourceTokenCount(GoldfishTokenType.Food));
            Assert.Equal(treasures, player.ResourceTokenCount(GoldfishTokenType.Treasure));
            Assert.Equal(remaining - 4, player.Library.Length);
            Assert.Equal(opponentRemaining - clues - food - treasures, game.Seats[1].Player.Library.Length);

            player.Remove(Assert.Single(player.Board, piece => piece.Id == 2));
            if (withManufactor)
            {
                player.Remove(Assert.Single(player.Board, piece => piece.Id == 4));
            }

            GoldfishEffects.AddPowerCounters(player, source, 2);

            Assert.Equal(clues + 2, player.ResourceTokenCount(GoldfishTokenType.Clue));
            Assert.Equal(food + (withTook ? 2 : 0), player.ResourceTokenCount(GoldfishTokenType.Food));
            Assert.Equal(treasures, player.ResourceTokenCount(GoldfishTokenType.Treasure));
            Assert.Equal(remaining - 4, player.Library.Length);
        });
    }

    /// <summary>Verifies that Reed declines a token-entry draw when the library is empty.</summary>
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

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void CastNext_RekiSkipsOnlyLethalLegendaryDraws(int left, bool castLegend)
    {
        GoldfishCard legend = ReadCard("Legendary spell", "Legendary Creature", "", "{0}", 0);
        GoldfishCard other = ReadCard("Ordinary spell", "Creature", "", "{0}", 0);
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Reki, legend, other, Blank, Blank, Blank, Blank, Blank, Blank]);
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var player = seat.Player;
            player.Hand.Remove(1);
            player.Resolve(1);
            player.MillFromTop(player.Library.Length - left);
            player.Policy.CastNext();
            player.Policy.CastNext();

            Assert.Null(seat.Loss);
            Assert.Contains(player.Board, p => p.Id == 3);
            Assert.Equal(castLegend, player.Board.Any(p => p.Id == 2));
            Assert.Equal(!castLegend, player.Hand.Contains(2));
        });
    }

    /// <summary>Initializes the test pilot's board and library state.</summary>
    private static TableGame Start(GoldfishDeck[] decks) =>
        new(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });

    /// <summary>Profiles the specified card for a Doctor draw-engine fixture.</summary>
    private static GoldfishCard ReadCard(string name, string type, string text, string cost, int value) =>
        Profile(Card(name, type, text, cost, value)).Library.Single(card => card.Name == name);
}
