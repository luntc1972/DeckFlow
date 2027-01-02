namespace DeckFlow.Core.Goldfish;

internal enum GoldfishSpellAction
{
    Draw,
    GainLife,
    AddCountersAndEvade,
    GrantDoubleStrike,
    DamageOthersByPower,
    Hold,
}

internal sealed record GoldfishCardSpellMode(GoldfishCard.CardType Type, IReadOnlyList<string> Lines,
    GoldfishSpellAction Action, int Amount = 0, int Choice = 0)
{
    internal readonly record struct RemovalOption(int Choice, TableRemoval.Victims Target, int Damage);

    internal IReadOnlyList<RemovalOption> Removal { get; init; } = [];
    internal int? LifeAtMost { get; init; }
    internal bool HasRemoval => Removal.Count > 0;

    internal bool RequiresCreature => Action is GoldfishSpellAction.AddCountersAndEvade
        or GoldfishSpellAction.GrantDoubleStrike or GoldfishSpellAction.DamageOthersByPower;
}
