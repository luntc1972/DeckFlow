namespace DeckFlow.Core.Goldfish;

internal enum GoldfishOperation
{
    Invalid,
    CreateToken,
    SearchLibrary,
    LookAtTop,
    AddPowerCounters,
    AddSourceCounters,
    GainLife,
    Scry,
    Surveil,
    GraveyardToTop,
    Mill,
    Draw,
    DrawUnlessPaid,
    DrainCaster,
    Recruit,
    GrantIndestructible,
    AddPowerPerArtifact,
    ShippedEffect,
    TapArtifactsForMana,
    TapWithCreatureForMana,
    Proliferate,
    ProtectPermanents,
    SacrificeToken,
    DamageOpponent,
    CopyNextSpell,
    BottomAndDraw,
    ExchangeHand,
}

internal enum GoldfishSourceCounter
{
    Power,
    Charge,
    Loyalty,
}

internal sealed record GoldfishRuleAction(GoldfishOperation Action, GoldfishCardFilter? Find = null, string? To = null,
    GoldfishCardFilter? Recipient = null, int Count = 0)
{
    internal GoldfishSourceCounter? Counter { get; init; }
    internal GoldfishCard.Effect? Effect { get; init; }
    internal string? Choice { get; init; }
    internal GoldfishTokenType? Resource { get; init; }
    internal GoldfishScalingToken? Token { get; init; }
    internal string? AttackSubtype { get; init; }
    internal GoldfishCard? AttackingToken { get; init; }
    internal bool BottomInOrder { get; init; }
    internal bool ExileToPlay { get; init; }
    internal int DamageToAcceptingOpponents { get; init; }
    internal bool SourcePower { get; init; }
}
