using DeckFlow.Web.Models.CutLab;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Defines the minimum evidence required for checked commander themes.</summary>
internal static class CutLabThemeEvidence
{
    // Why: The Fourth Doctor's 1-2-deck EDHREC themes are too thin to drive off-theme cuts.
    internal const int MinThemeDeckSample = 20;

    /// <summary>Returns the smallest below-sample count among known checked themes.</summary>
    internal static int? ThinCheckedThemeDeckCount(
        IEnumerable<string> checkedSlugs,
        IReadOnlyList<CutLabCommanderTheme> knownThemes)
    {
        HashSet<string> checkedSet = new(checkedSlugs, StringComparer.OrdinalIgnoreCase);
        int? smallest = null;
        foreach (CutLabCommanderTheme theme in knownThemes)
        {
            if (checkedSet.Contains(theme.Slug) && theme.DeckCount < MinThemeDeckSample)
            {
                smallest = smallest.HasValue ? Math.Min(smallest.Value, theme.DeckCount) : theme.DeckCount;
            }
        }

        return smallest;
    }
}
