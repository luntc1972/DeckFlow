using System.Buffers;

namespace DeckFlow.Core.Reporting;

/// <summary>
/// Filters out generic card-type categories (Creature, Instant, etc.) that carry no deck-strategy value.
/// </summary>
public static class CategoryFilter
{
    internal const int MinimumLabelLength = 2;
    internal const int MaximumLabelLength = 40;
    internal const int MaximumLabelWords = 4;
    internal const string JunkPunctuation = "?!,;";
    internal const string JunkEllipsis = "...";

    private static readonly SearchValues<char> JunkPunctuationValues = SearchValues.Create(JunkPunctuation);

    internal static IReadOnlyCollection<string> GenericCategories => ExcludedCategories;

    private static readonly HashSet<string> ExcludedCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "Artifact",
        "Artifacts",
        "Battle",
        "Battles",
        "Creature",
        "Creatures",
        "Enchantment",
        "Enchantments",
        "Instant",
        "Instants",
        "Mainboard",
        "Maybeboard",
        "Planeswalker",
        "Planeswalkers",
        "Sorcery",
        "Sorceries",
    };

    /// <summary>Returns whether <paramref name="category"/> is a strategy-relevant category.</summary>
    /// <param name="category">Category label to evaluate.</param>
    /// <returns><see langword="true"/> when the category is non-empty and not excluded; otherwise <see langword="false"/>.</returns>
    public static bool IsIncluded(string? category)
    {
        return !string.IsNullOrWhiteSpace(category) && !ExcludedCategories.Contains(category);
    }

    /// <summary>Returns whether <paramref name="category"/> is included and passes the junk checks.</summary>
    public static bool IsEligible(string? category) => IsIncluded(category) && !IsJunk(category);

    /// <summary>Returns whether <paramref name="category"/> is syntactic junk rather than a useful strategy label.</summary>
    /// <param name="category">Category label to evaluate.</param>
    /// <returns><see langword="true"/> when the category is null, blank, contains digits or sentence punctuation, has five or more words, contains non-ASCII text, or otherwise matches the junk heuristics.</returns>
    public static bool IsJunk(string? category)
    {
        if (string.IsNullOrWhiteSpace(category))
        {
            return true;
        }

        var trimmed = category.Trim();
        if (trimmed.Any(char.IsAsciiDigit) || trimmed.Length < MinimumLabelLength || trimmed.Length > MaximumLabelLength)
        {
            return true;
        }

        if (trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length > MaximumLabelWords)
        {
            return true;
        }

        if (trimmed.AsSpan().IndexOfAny(JunkPunctuationValues) >= 0 ||
            trimmed.Contains(JunkEllipsis, StringComparison.Ordinal) ||
            trimmed.EndsWith(".", StringComparison.Ordinal))
        {
            return true;
        }

        return trimmed.Any(character => character > 127);
    }

    /// <summary>
    /// Returns non-generic categories when present, otherwise preserves the original category labels.
    /// </summary>
    /// <param name="categories">Observed category labels.</param>
    /// <returns>Filtered category labels, or the original labels when none survive the filter.</returns>
    public static IReadOnlyList<string> IncludedOrFallback(IEnumerable<string> categories)
    {
        var nonEmptyItems = categories
            .Where(category => !string.IsNullOrWhiteSpace(category))
            .ToList();
        var nonJunkItems = nonEmptyItems
            .Where(category => !IsJunk(category))
            .ToList();
        var included = nonJunkItems
            .Where(IsIncluded)
            .ToList();

        return included.Count > 0 ? included : nonJunkItems;
    }
}
