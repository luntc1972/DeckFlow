namespace DeckFlow.Core.Goldfish;

internal enum GoldfishOperation
{
    CreateToken,
    SearchLibrary,
    LookAtTop,
    AddPowerCounters,
    GainLife,
    Draw,
    DrawUnlessPaid,
    GrantIndestructible,
}

internal sealed record GoldfishRuleAction(GoldfishOperation Action, GoldfishCardFilter? Find = null, string? To = null,
    GoldfishCardFilter? Recipient = null, int Count = 0)
{
    internal GoldfishCard.Effect? Effect { get; init; }
    internal string? Choice { get; init; }
    internal GoldfishScalingToken? Token { get; init; }
    internal bool SourcePower { get; init; }
}
