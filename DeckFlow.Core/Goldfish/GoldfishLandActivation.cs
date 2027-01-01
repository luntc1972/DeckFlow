using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal enum GoldfishLandAction
{
    Scry,
    CreateToken,
    GraveyardToTop,
    CantBeBlocked,
    Pump,
    Untap,
}

internal enum GoldfishLandTarget
{
    None,
    Creature,
    LegendaryCreature,
    LegendaryPermanent,
}

/// <summary>An exact printed utility ability that always includes tapping its land.</summary>
internal sealed record GoldfishLandActivation(string Line, Cost Cost, GoldfishLandAction Action,
    bool TapCreature, bool RequiresLegendaryCreature, int Count = 0, GoldfishTokenType? Token = null,
    CardType GraveyardType = default, GoldfishLandTarget Target = GoldfishLandTarget.None,
    int Power = 0, int Toughness = 0);
