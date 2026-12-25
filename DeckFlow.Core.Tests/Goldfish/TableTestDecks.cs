using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

internal static class TableTestDecks
{
    internal static GoldfishDeck[] Create(GoldfishCard? seatTwoCommander = null) =>
        Enumerable.Range(0, TableSimulator.SeatCount).Select(position => new GoldfishDeck(
            [position == 2 && seatTwoCommander is not null ? seatTwoCommander : Blank with { Name = $"Commander {position}" }],
            Enumerable.Range(0, 60).Select(index => Land with { Name = $"Seat {position} land {index}" }).ToArray(),
            [])).ToArray();

    internal static TableGame Scripted() => new(Create(), 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true });

    internal static GoldfishCard Creature(string name, int power, params Effect[] effects) => new()
    {
        Name = name,
        IsCreature = true,
        IsPermanent = true,
        Types = CardType.Creature,
        Power = power,
        Effects = effects,
        IsModelled = true,
    };

    internal static GoldfishPlayer.Permanent AddCreature(TableGame.Seat seat, GoldfishCard card)
    {
        var permanent = new GoldfishPlayer.Permanent(card, -1, 0, false, false, card.Power);
        seat.Player.Board.Add(permanent);
        return permanent;
    }
}
