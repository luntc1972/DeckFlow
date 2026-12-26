using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

internal static class TableAnswerTestDecks
{
    internal static GoldfishCard Island => Land with
    {
        Name = "Island",
        LandMana = new Mana(ManaColor.Blue, 1),
        LandTypes = ManaColor.Blue,
    };

    internal static GoldfishCard Interaction(string text, string type = "Instant", string cost = "{U}") =>
        Profile(Card("Interaction", type, text, cost, 1)).Library.First(card => card.Name == "Interaction");

    internal static TableGame Game(GoldfishDeck[] decks) =>
        new(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true });

    internal static GoldfishPlayer.Permanent Prepare(TableGame.Seat seat, int hand, int land)
    {
        seat.Player.Hand.Clear();
        seat.Player.Hand.Add(hand);
        seat.Player.EnterLand(land, forceTapped: false);
        return seat.Player.Board[^1];
    }

    internal static GoldfishCard Body(string name, int power, int cost) => Spell(name, cost) with
    {
        IsPermanent = true,
        IsCreature = true,
        Types = CardType.Creature,
        Power = power,
    };
}
