namespace DeckFlow.Core.Goldfish;

/// <summary>Prevents catalog shortcuts from bypassing the actual effects of listed combinations.</summary>
internal sealed class GoldfishComboPolicy(string[][] combinations, GoldfishComboPolicy.Loop[]? loops = null,
    GoldfishComboPolicy.SettledLandAbility[]? settled = null)
{
    internal sealed record SettledLandAbility(string Line, bool RequiresIdleBoard);

    private readonly HashSet<string> _settled = (settled ?? []).Where(entry => !entry.RequiresIdleBoard)
        .Select(entry => entry.Line).ToHashSet(StringComparer.Ordinal);
    private readonly HashSet<string> _dormant = (settled ?? []).Where(entry => entry.RequiresIdleBoard)
        .Select(entry => entry.Line).ToHashSet(StringComparer.Ordinal);

    internal bool IsSettledLandAbility(ReadOnlySpan<char> line) =>
        _settled.GetAlternateLookup<ReadOnlySpan<char>>().Contains(line);

    internal bool IsDormantDuringMill(ReadOnlySpan<char> line) =>
        _dormant.GetAlternateLookup<ReadOnlySpan<char>>().Contains(line);

    /// <summary>Controls a finite repeat when the counter trigger has another legal recipient.</summary>
    internal sealed record InvestigationPlan(int CounterGoal, int ExtraTriggerGoal, int ReserveTriggers);

    internal InvestigationPlan? Investigation { get; init; }

    internal bool RepeatInvestigation(int counters, bool extraTriggers, int remaining, int? scriptedGoal) =>
        Investigation is { } plan && remaining > plan.ReserveTriggers
        && counters < (scriptedGoal ?? (extraTriggers ? plan.ExtraTriggerGoal : plan.CounterGoal));

    internal sealed record Loop(string[] Pieces, GoldfishCard.EffectKind Activate, bool UseTreasures, int FoodCost)
    {
        internal bool Accepts(int index, GoldfishCard card) =>
            string.Equals(Pieces[index], card.Name, StringComparison.OrdinalIgnoreCase);
    }

    internal Loop? FindLoop(IReadOnlyList<string> pieces)
    {
        foreach (var loop in loops ?? [])
        {
            if (Matches(loop.Pieces, pieces))
            {
                return loop;
            }
        }
        return null;
    }

    private static bool Matches(string[] names, IReadOnlyList<string> pieces) =>
        pieces.Count == names.Length && names.All(name => pieces.Contains(name, StringComparer.OrdinalIgnoreCase));

    internal bool RequiresIndividualResolution(IReadOnlyList<string> pieces)
    {
        foreach (var names in combinations)
        {
            if (Matches(names, pieces))
            {
                return true;
            }
        }
        return false;
    }
}
