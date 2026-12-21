using DeckFlow.Core.CutLab;
using DeckFlow.Web.Models.CutLab;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Defines the minimum evidence required for checked commander themes.</summary>
internal static class CutLabThemeEvidence
{
    // Why: The Fourth Doctor's 1-2-deck EDHREC themes are too thin to drive off-theme cuts.
    internal const int MinThemeDeckSample = 20;

    /// <summary>Formats the structural-cut fallback note for checked themes with thin evidence.</summary>
    internal static string? ThinThemeNote(
        IEnumerable<string> checkedSlugs,
        IReadOnlyList<CutLabCommanderTheme> knownThemes)
    {
        int? deckCount = ThinCheckedThemeDeckCount(checkedSlugs, knownThemes);
        return deckCount.HasValue
            ? $"Theme data too thin ({deckCount.Value} decks) — using structural cuts."
            : null;
    }

    /// <summary>Returns the smallest below-sample count among known checked themes.</summary>
    internal static int? ThinCheckedThemeDeckCount(
        IEnumerable<string> checkedSlugs,
        IReadOnlyList<CutLabCommanderTheme> knownThemes)
    {
        HashSet<string> checkedSet = new(checkedSlugs, StringComparer.OrdinalIgnoreCase);
        return knownThemes
            .Where(theme => checkedSet.Contains(theme.Slug) && theme.DeckCount < MinThemeDeckSample)
            .Min(theme => (int?)theme.DeckCount);
    }
}
