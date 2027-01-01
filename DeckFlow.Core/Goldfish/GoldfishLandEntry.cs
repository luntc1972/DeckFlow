namespace DeckFlow.Core.Goldfish;

internal enum GoldfishLandCondition
{
    PayLife,
    MinimumLands,
    MaximumLands,
    MinimumBasicLands,
    MinimumTypedLands,
    RevealLand,
    MinimumOpponents,
    LegendaryCreature,
    MinimumOpponentLands,
}

/// <summary>Determines whether a land enters tapped, before entry triggers see it.</summary>
internal sealed record GoldfishLandEntry(GoldfishLandCondition Condition, int Count, GoldfishCard.ManaColor LandTypes, int LifeFloor);
