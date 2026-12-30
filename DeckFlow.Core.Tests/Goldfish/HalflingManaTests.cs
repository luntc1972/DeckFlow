using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Delighted Halfling's two tap abilities have distinct payments and spell protection.</summary>
public sealed class HalflingManaTests
{
    private static readonly GoldfishCard Halfling = Profile(Card("Delighted Halfling", "Creature — Halfling Citizen",
        "{T}: Add {C}.\n{T}: Add one mana of any color. Spend this mana only to cast a legendary spell, and that spell can't be countered.", "{G}", 1)
        with
    {
        ProducedMana = ["W", "U", "B", "R", "G", "C"],
    }).Library.Single(card => card.Name == "Delighted Halfling");

    /// <summary>Verifies that Halfling's colored mana is restricted to legendary spells and cannot fund the ordinary answer reserve.</summary>
    [Fact]
    public void Pay_HalflingCannotColorAnOrdinarySpellOrItsAnswerReserve()
    {
        GoldfishCard ordinary = Profile(Card("Ordinary spell", "Creature", "", "{U}", 1))
            .Library.Single(card => card.Name == "Ordinary spell");
        TableGame game = Setup(ordinary);
        game.Seats[0].Player.Resolve(1);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer player = seat.Player;
            Cost spell = player.CostToPay(2, out int tax);
            Assert.False(player.Mana.Pay(spell, tax, spend: false));
            player.Mana.Float(new Mana(ManaColor.Red, 1));
            Assert.False(player.Mana.Pay(new Cost { Generic = 1 }, reserve: spell, spend: false));
            Assert.True(player.Mana.Pay(new Cost { Symbols = [new Symbol(ManaColor.Colorless, 0)] }));
        });
    }

    /// <summary>Verifies that only the legendary colored payment mode protects the spell from being countered.</summary>
    [Theory]
    [InlineData("{4}{U}", true)]
    [InlineData("{4}{C}", false)]
    public void Cast_LegendarySpell_PaymentModeDeterminesCounterProtection(string manaCost, bool protects)
    {
        GoldfishCard legend = Profile(Card("Legend", "Legendary Creature", "", manaCost, 5))
            .Library.Single(card => card.Name == "Legend");
        GoldfishCard answer = Profile(Card("Answer", "Instant", "Counter target spell.", "{1}", 1))
            .Library.Single(card => card.Name == "Answer");
        TableGame game = Setup(legend, answer);
        game.Seats[0].Player.Resolve(1);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            GoldfishPlayer opponent = game.Seats[1].Player;
            opponent.Hand.Clear();
            opponent.Hand.Add(1);
            opponent.EnterLand(2);
            GoldfishPlayer player = seat.Player;
            player.Hand.Add(2);
            player.Mana.Float(new Mana(ManaColor.Red, 4));

            Assert.True(player.Mana.Pay(player.CostToPay(2, out int tax), tax));
            Assert.Equal(protects, player.Cast(2));
            Assert.Equal(protects, opponent.Hand.Contains(1));
        });
    }

    /// <summary>Creates a table fixture with Halfling, the spell, and the opposing answer.</summary>
    private static TableGame Setup(GoldfishCard spell, GoldfishCard? answer = null)
    {
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Halfling, spell]);
        if (answer is not null)
        {
            decks[1] = Deck([Blank], [answer, Land]);
        }

        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
    }
}
