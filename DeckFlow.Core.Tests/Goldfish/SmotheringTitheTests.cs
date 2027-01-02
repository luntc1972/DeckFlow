using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Smothering Tithe uses each opponent's real draws and real payments.</summary>
public sealed class SmotheringTitheTests
{
    private const string Name = "Smothering Tithe";
    private const string Line = "Whenever an opponent draws a card, that player may pay {2}. If the player doesn't, you create a Treasure token.";
    private const string Toll = "Collector of Pages";
    private const string One = "Whenever an opponent draws a card, that player may pay {1}. If the player doesn't, you create a Treasure token.";
    private const string Local = $$"""
        {"card":"{{Toll}}","note":"Create Treasure for each unpaid draw.",
         "abilities":[{"line":"{{One}}","requires":"enchantment","when":"opponentDrawsCard",
                       "kind":"treasureUnlessPaid","cost":"{1}"}]}
        """;

    private const string Reminder = " (It's an artifact with \"{T}, Sacrifice this token: Add one mana of any color.\")";

    [Fact]
    public void Profile_ExactTreasureReminder_ValidatesPrintedAndRenamedTax()
    {
        var tax = Read(Name, Line + Reminder, GoldfishCardRules.Default);
        Assert.True(tax.IsModelled);
        Assert.True(tax.PrintedAbilitiesBound);
        Assert.Equal(GoldfishCardStatus.Full, tax.ReadingStatus);
        Assert.Equal(2, Assert.Single(tax.Effects).Amount);
        var local = GoldfishMerchantTests.LocalRules(Local);
        Assert.Equal(1, Assert.Single(Read(Toll, One + Reminder, local).Effects).Amount);
        var wrong = Reminder.Replace("Add one mana of any color.", "Draw a card.");
        Assert.Throws<InvalidDataException>(() => Read(Toll, One + wrong, local));
        Assert.Empty(Read(Name, Line + wrong, GoldfishCardRules.Default).Effects);
        Assert.Empty(Read(Name, Line + Reminder + " \"Draw a card.\"", GoldfishCardRules.Default).Effects);
    }

    [Fact]
    public void Profile_DrawTax_OwnsOneLineAndRespectsDisable()
    {
        var card = Read(Name, Line, GoldfishCardRules.Default);
        Assert.True(card.PrintedAbilitiesBound);
        Assert.Equal(GoldfishCardStatus.Full, card.ReadingStatus);
        Assert.Equal(2, Assert.Single(card.Effects).Amount);
        var disabled = GoldfishMerchantTests.LocalRules("""{"card":"Smothering Tithe","enabled":false}""");
        Assert.Empty(Read(Name, Line, disabled).Effects);
        Assert.Empty(Read(Name, One, GoldfishCardRules.Default).Effects);
    }

    [Theory]
    [InlineData("{0}")]
    [InlineData("{R}")]
    [InlineData("{2}")]
    public void Load_DrawTax_RejectsWrongOrUnsupportedCost(string cost)
    {
        string invalid = Local.Replace("\"cost\":\"{1}\"", $"\"cost\":\"{cost}\"");
        Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules(invalid));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Draw_OneManaTax_ChargesOnlyDrawerOncePerCard(bool stack)
    {
        var rules = GoldfishMerchantTests.LocalRules(Local);
        var tax = Read(Toll, One, rules);
        var decks = TableTestDecks.Create();
        decks[1] = Deck([Blank], [tax]) with { CardRules = rules };
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            ran = true;
            var owner = game.Seats[1].Player;
            Assert.True(owner.Hand.Remove(1));
            owner.Resolve(1);
            active.Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            if (pilot is null)
            {
                active.Player.Draw(2);
            }
            else
            {
                pilot.AdvanceTurnAction(() => active.Player.Draw(2));
            }
            Assert.Equal(0, active.Player.Mana.Available);
            Assert.Equal(1, owner.Mana.Treasure);
        });
        Assert.True(ran);
    }

    private static GoldfishCard Read(string name, string line, GoldfishCardRules rules)
    {
        var (_, library) = GoldfishCardProfiler.ProfileCards(
            [new DeckFlow.Core.Manabase.DeckCardEntry { Card = Card(name, "Enchantment", line), Quantity = 1 }], rules);
        return Assert.Single(library);
    }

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
