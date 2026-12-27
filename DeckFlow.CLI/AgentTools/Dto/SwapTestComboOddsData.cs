using DeckFlow.Web.Services.Goldfish;

namespace DeckFlow.CLI.AgentTools.Dto;

internal sealed class SwapTestComboOddsData(SwapComboOdds odds)
{
    /// <summary>Explains what the percentages measure.</summary>
    public string Meaning { get; } =
        "Chance of having seen every piece of a listed combo. This is not a chance of winning. Mana is ignored.";

    /// <summary>Current and variant percentages at each draw checkpoint.</summary>
    public IReadOnlyList<SwapTestComboOddsRowData> Rows { get; } = odds.Before.Rows.Zip(odds.After.Rows,
        (before, after) => new SwapTestComboOddsRowData(before.CardsSeen, 100 * before.Natural, 100 * after.Natural,
            100 * before.WithTutors, 100 * after.WithTutors)).ToArray();

    /// <summary>Tutors counted in either list.</summary>
    public IReadOnlyList<string> TutorsCounted { get; } =
        odds.Before.TutorsCounted.Union(odds.After.TutorsCounted, StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>Tutors omitted from the odds in either list.</summary>
    public IReadOnlyList<string> TutorsNotCounted { get; } =
        odds.Before.TutorsNotCounted.Union(odds.After.TutorsNotCounted, StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>Unsupported combos gained after the swap.</summary>
    public IReadOnlyList<IReadOnlyList<string>> CombosAdded { get; } = odds.CombosAdded;

    /// <summary>Unsupported combos lost after the swap.</summary>
    public IReadOnlyList<IReadOnlyList<string>> CombosRemoved { get; } = odds.CombosRemoved;
}
