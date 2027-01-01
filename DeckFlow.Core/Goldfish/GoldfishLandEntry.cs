namespace DeckFlow.Core.Goldfish;

/// <summary>Choose the entry mode once before other players can respond.</summary>
internal sealed record GoldfishLandTrigger(bool UntappedOnly, GoldfishCardRule Default,
    GoldfishCardRule? OnDescendShortfall, int LifeFloor);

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
