using DeckFlow.Web.Models;

namespace DeckFlow.Web.Services.Categories;

/// <summary>
/// Contains the ranked category suggestion presentation shared by consumers.
/// </summary>
/// <param name="RankedRows">The category rows in display order.</param>
/// <param name="MergedCategoriesText">The copy text in the same order as the ranked rows.</param>
/// <param name="NoSuggestionsMessage">The empty-result explanation, or null when suggestions were found.</param>
public sealed record CategorySuggestionPresentationResult(
    IReadOnlyList<CategoryWeightRow> RankedRows,
    string MergedCategoriesText,
    string? NoSuggestionsMessage);
