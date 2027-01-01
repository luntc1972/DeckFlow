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
    Animate,
}

internal enum GoldfishLandTarget
{
    None,
    Creature,
    LegendaryCreature,
    LegendaryPermanent,
}

/// <summary>Characteristics added to a land until cleanup, without replacing its existing abilities.</summary>
internal sealed record GoldfishLandAnimation(bool Artifact, bool Flying, bool Infect, bool AllCreatureTypes,
    IReadOnlyList<string> Subtypes);

/// <summary>An exact printed land ability including its costs and resolution.</summary>
internal sealed record GoldfishLandActivation(string Line, Cost Cost, GoldfishLandAction Action,
    bool TapCreature, bool RequiresLegendaryCreature, int Count = 0, GoldfishTokenType? Token = null,
    CardType GraveyardType = default, GoldfishLandTarget Target = GoldfishLandTarget.None,
    int Power = 0, int Toughness = 0, GoldfishLandAnimation? Animation = null)
{
    internal bool TapSource => Action != GoldfishLandAction.Animate;
}
