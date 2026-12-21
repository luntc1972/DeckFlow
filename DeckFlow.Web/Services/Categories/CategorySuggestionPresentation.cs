using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Reporting;

namespace DeckFlow.Web.Services.Categories;

/// <summary>
/// Builds the shared ranked category rows and copy text for suggestion results.
/// </summary>
public static class CategorySuggestionPresentation
{
    /// <summary>
    /// Builds the presentation used by category suggestion consumers.
    /// </summary>
    /// <param name="result">The suggestions and cached deck counts to present.</param>
    /// <returns>Ranked rows, matching merged text, and an optional empty-result message.</returns>
    public static CategorySuggestionPresentationResult Build(CategorySuggestionResult result)
    {
        var weighted = CategorySuggestionReporter.MergeWeighted(
            result.ExactCategories,
            result.InferredCategories,
            result.EdhrecCategories,
            result.TaggerCategories);
        // Why: ranked display rows drive both the weighted table and plain copy text so they agree on screen.
        var rankedRows = CategoryWeightRowFactory.Build(
            weighted, result.CategoryDeckCounts, result.CardDeckTotals.TotalDeckCount);
        return new CategorySuggestionPresentationResult(
            rankedRows,
            CategorySuggestionReporter.ToText(rankedRows.Select(row => row.Category), result.CardName),
            result.NothingFound
                ? CategorySuggestionMessageBuilder.BuildNoSuggestionsMessage(result.CardName, result.CardDeckTotals)
                : null);
    }
}
