using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Creates reusable tabletop fixtures for removal, counters, and opposing responses.</summary>
internal static class TableAnswerTestDecks
{
    internal static GoldfishCard Island => Land with
    {
        Name = "Island",
        LandMana = new Mana(ManaColor.Blue, 1),
        LandTypes = ManaColor.Blue,
    };

    /// <summary>Creates an interaction card with the targeting and response traits required by the fixture.</summary>
    internal static GoldfishCard Interaction(string text, string type = "Instant", string cost = "{U}") =>
        Profile(Card("Interaction", type, text, cost, 1)).Library.First(card => card.Name == "Interaction");

    /// <summary>Creates a deterministic table with the supplied test decks in seat order.</summary>
    internal static TableGame Game(GoldfishDeck[] decks) =>
        new(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true });

    /// <summary>Positions the requested cards for a scripted table interaction.</summary>
    internal static GoldfishPlayer.Permanent Prepare(TableGame.Seat seat, int hand, int land)
    {
        seat.Player.Hand.Clear();
        seat.Player.Hand.Add(hand);
        seat.Player.EnterLand(land, forceTapped: false);
        return seat.Player.Board[^1];
    }

    /// <summary>Creates a creature profile with known combat stats and casting cost.</summary>
    internal static GoldfishCard Body(string name, int power, int cost) => Spell(name, cost) with
    {
        IsPermanent = true,
        IsCreature = true,
        Types = CardType.Creature,
        Power = power,
    };
}
