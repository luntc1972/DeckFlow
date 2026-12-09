namespace DeckFlow.CLI.AgentTools.Dto;

/// <summary>Category suggestions, source coverage, and shared presentation output.</summary>
internal sealed record CategorySuggestData(
    string CardName,
    IReadOnlyList<string> ExactCategories,
    IReadOnlyList<string> InferredCategories,
    IReadOnlyList<string> EdhrecCategories,
    IReadOnlyList<string> TaggerCategories,
    IReadOnlyDictionary<string, int> CategoryDeckCounts,
    CardDeckTotalsData CardDeckTotals,
    IReadOnlyList<string> UsedSources,
    bool NothingFound,
    IReadOnlyList<CategoryWeightRowData> RankedCategories,
    string MergedCategoriesText,
    string? NoSuggestionsMessage);
