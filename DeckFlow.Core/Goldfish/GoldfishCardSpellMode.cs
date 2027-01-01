namespace DeckFlow.Core.Goldfish;

internal enum GoldfishSpellAction
{
    Draw,
    GainLife,
    AddCountersAndEvade,
    GrantDoubleStrike,
    DamageOthersByPower,
}

internal sealed record GoldfishCardSpellMode(GoldfishCard.CardType Type, IReadOnlyList<string> Lines,
    GoldfishSpellAction Action, int Amount = 0, int Choice = 0)
{
    internal bool RequiresCreature => Action is GoldfishSpellAction.AddCountersAndEvade
        or GoldfishSpellAction.GrantDoubleStrike or GoldfishSpellAction.DamageOthersByPower;
}
