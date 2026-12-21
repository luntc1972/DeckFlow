namespace DeckFlow.Core.Knowledge;

/// <summary>
/// Computes category suggestions for cards using the cached store, reference decks, and fallbacks.
/// </summary>
public interface ICategorySuggestionService
{
    /// <summary>
    /// Executes a lookup for category suggestions.
    /// </summary>
    /// <param name="request">Request describing the lookup mode.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<CategorySuggestionResult> SuggestAsync(CategorySuggestionRequest request, CancellationToken cancellationToken = default);
}
