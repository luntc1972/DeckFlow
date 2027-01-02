namespace DeckFlow.Core.Goldfish;

internal enum GoldfishSpellAction
{
    Draw,
    GainLife,
    AddCountersAndEvade,
    GrantDoubleStrike,
    DamageOthersByPower,
    Hold,
    SearchToHand,
    DamageAndGainLife,
    DoubleAndHalveLife,
    GrantDeathReturn,
}

internal sealed record GoldfishCardSpellMode(GoldfishCard.CardType Type, IReadOnlyList<string> Lines,
    GoldfishSpellAction Action, int Amount = 0, int Choice = 0)
{
    internal readonly record struct RemovalOption(int Choice, TableRemoval.Victims Target, int Damage);

    internal IReadOnlyList<RemovalOption> Removal { get; init; } = [];
    internal int? LifeAtMost { get; init; }
    internal bool HasRemoval => Removal.Count > 0;

    internal bool SacrificeCreature { get; init; }
    internal bool AllowComboPiece { get; init; }
    internal string? FaceCost { get; init; }
    internal string? VariableCost { get; init; }
    internal int? Opponent { get; init; }
    internal bool HasCastingChoice => Action is GoldfishSpellAction.SearchToHand or GoldfishSpellAction.DamageAndGainLife
        or GoldfishSpellAction.DoubleAndHalveLife or GoldfishSpellAction.GrantDeathReturn;

    // Local aliases can use a bundled template with a different self-reference and X policy.
    internal bool MatchesTemplate(string name, string otherName, GoldfishCardSpellMode template) =>
        template.Action == Action && template.Type == Type && template.SacrificeCreature == SacrificeCreature
        && template.VariableCost == VariableCost && template.FaceCost == FaceCost && template.Lines.Count == Lines.Count
        && (Action != GoldfishSpellAction.GrantDeathReturn || template.Amount == Amount)
        && (Action == GoldfishSpellAction.DamageAndGainLife
            ? Lines[0] == template.Lines[0] && Lines[1] == template.Lines[1].Replace(otherName, name, StringComparison.Ordinal)
            : Lines.SequenceEqual(template.Lines));

    internal bool RequiresCreature => Action is GoldfishSpellAction.AddCountersAndEvade
        or GoldfishSpellAction.GrantDoubleStrike or GoldfishSpellAction.DamageOthersByPower
        or GoldfishSpellAction.GrantDeathReturn;
}
