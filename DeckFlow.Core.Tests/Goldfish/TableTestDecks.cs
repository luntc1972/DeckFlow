using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Supplies reusable decks and placements for deterministic table tests.</summary>
internal static class TableTestDecks
{
    /// <summary>Creates the default four-deck table used as a starting point by test fixtures.</summary>
    internal static GoldfishDeck[] Create(GoldfishCard? seatTwoCommander = null) =>
        Enumerable.Range(0, TableSimulator.SeatCount).Select(position => new GoldfishDeck(
            [position == 2 && seatTwoCommander is not null ? seatTwoCommander : Blank with { Name = $"Commander {position}" }],
            Enumerable.Range(0, 60).Select(index => Land with { Name = $"Seat {position} land {index}" }).ToArray(),
            [])).ToArray();

    /// <summary>Creates a scripted table configuration using the provided card and action placements.</summary>
    internal static TableGame Scripted() => new(Create(), 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true });

    /// <summary>Builds a creature profile with the stats and abilities needed by a table fixture.</summary>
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

    internal static GoldfishCounterDamage CounterDamage(bool growth)
    {
        var rule = GoldfishCardRules.Default.CounterDamageTemplate!;
        string middle = growth ? rule.GrowthLine + "\n" : "";
        return rule with { BoundText = $"{rule.EntryLine}\n{middle}{rule.DamageLine}", CanGrow = growth };
    }

    /// <summary>Places a fixture creature on the specified seat's battlefield.</summary>
    internal static GoldfishPlayer.Permanent AddCreature(TableGame.Seat seat, GoldfishCard card)
    {
        var permanent = new GoldfishPlayer.Permanent(card, -1, 0, false, false, card.Power);
        seat.Player.Board.Add(permanent);
        return permanent;
    }
}
