namespace DeckFlow.Core.Goldfish;

/// <summary>A spell with X chosen for an additional cost, independently of the mana cost.</summary>
internal sealed record GoldfishCardVariableSweep(string CostLine, string EffectLine,
    GoldfishVariableCost Cost, GoldfishSweepEffect Effect, int MaxX)
{
    internal bool Matches(GoldfishCard card, string frontOracle) =>
        card.IsInstantOrSorcerySpell && !card.CastingCost.HasX
        && frontOracle.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            is [var cost, var effect] && cost == CostLine && effect == EffectLine;
}

internal enum GoldfishVariableCost { DiscardCards, PayLife }

internal enum GoldfishSweepEffect { DamageEachCreatureAndPlayer, WeakenAllCreatures }
