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
    SearchToHand,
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
    internal GoldfishScalingToken? ScalingToken { get; init; }
    internal bool Sacrifice { get; init; }
    internal int MinimumArtifacts { get; init; }
    internal CardType SearchType { get; init; }
    internal int XSymbols { get; init; }
    internal GoldfishLandActivationPolicy? Policy { get; init; }

    internal bool TapSource => Action != GoldfishLandAction.Animate;
}

/// <summary>Optional activation preferences apply only to the pilot, never to legal payment.</summary>
internal sealed record GoldfishLandActivationPolicy(bool AfterCombat, int MinimumLands, int MinimumX);
