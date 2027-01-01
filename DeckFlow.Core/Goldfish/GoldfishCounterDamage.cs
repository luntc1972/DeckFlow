namespace DeckFlow.Core.Goldfish;

/// <summary>Converts paid X into counters and individual counters into targeted damage.</summary>
internal sealed record GoldfishCounterDamage(int ManaPerX, int AddCounterCost, string EntryLine, string DamageLine)
{
    internal GoldfishCard.Cost GrowthCost { get; } = new() { Generic = AddCounterCost };
    internal string GrowthLine { get; } = $"{{{AddCounterCost}}}: Put a +1/+1 counter on this creature.";

    internal string? BoundText { get; init; }
    internal bool CanGrow { get; init; }

    internal bool Matches(GoldfishCard card, string? printedCost, out bool canGrow)
    {
        canGrow = false;
        if (!card.IsCreature || !card.Types.HasFlag(GoldfishCard.CardType.Artifact)
            || !card.CastingCost.HasX || printedCost != string.Concat(Enumerable.Repeat("{X}", ManaPerX)))
        {
            return false;
        }
        var lines = card.OracleText.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        canGrow = lines.Length == 3 && AddCounterCost > 0 && lines[1] == GrowthLine;
        return (lines.Length == 2 || canGrow) && lines[0] == EntryLine && lines[^1] == DamageLine;
    }
}
