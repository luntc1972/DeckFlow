using RestSharp;

namespace DeckFlow.Core.Integration.Scryfall;

/// <summary>Resolves Scryfall card references for packet services.</summary>
public interface IScryfallCardResolver
{
    /// <summary>
    /// Executes a single Scryfall collection request and returns the raw response.
    /// </summary>
    Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(RestRequest request, CancellationToken cancellationToken)
        => ExecuteCollectionAsync(request, cancellationToken, null);

    /// <summary>
    /// Executes a collection request, invoking the admission callback immediately before an upstream attempt.
    /// </summary>
    Task<RestResponse<ScryfallCollectionResponse>> ExecuteCollectionAsync(RestRequest request, CancellationToken cancellationToken, Action? onRequestAdmitted);

    /// <summary>
    /// Performs the shared exact-name fallback search used when collection lookup misses a card.
    /// </summary>
    Task<ScryfallCard?> SearchFallbackCardAsync(string cardName, CancellationToken cancellationToken);

    /// <summary>
    /// Performs the analysis-specific printed-name fallback search used when collection lookup misses a card.
    /// </summary>
    Task<ScryfallCard?> SearchPrintingFallbackCardAsync(string cardName, CancellationToken cancellationToken);

    /// <summary>
    /// Batch-capable sibling of <see cref="SearchFallbackCardAsync"/>: resolves many exact-name misses
    /// with as few <c>cards/search</c> requests as possible. Returns <c>null</c> (not an empty list)
    /// only when the batched query itself was rejected (HTTP 400) -- a caller must then degrade to
    /// per-card resolution over the SAME name list rather than treating a 400 as "nothing matched".
    /// Every other outcome (including a 404, meaning every term missed) returns a non-null,
    /// possibly-empty list. The default body preserves today's exact behavior for every implementer
    /// that does not override it: it loops <see cref="SearchFallbackCardAsync"/> once per name, so
    /// existing test doubles keep their current per-name call-count assertions with zero edits.
    /// </summary>
    async Task<IReadOnlyList<ScryfallCard>?> SearchFallbackCardsAsync(IReadOnlyList<string> cardNames, CancellationToken cancellationToken)
    {
        var results = new List<ScryfallCard>();
        foreach (var cardName in cardNames)
        {
            var card = await SearchFallbackCardAsync(cardName, cancellationToken).ConfigureAwait(false);
            if (card is not null)
            {
                results.Add(card);
            }
        }

        return results;
    }

    /// <summary>
    /// Executes a strict fuzzy <c>/cards/named</c> lookup and returns the raw response for downstream 404-body inspection.
    /// </summary>
    Task<RestResponse<ScryfallCard>> ExecuteNamedFuzzyAsync(string cardName, CancellationToken cancellationToken)
        => throw new NotSupportedException(
            $"{nameof(ExecuteNamedFuzzyAsync)} requires a concrete {nameof(ScryfallCardResolver)} implementation.");

    /// <summary>
    /// Resolves a single card by name: an exact collection lookup with a normalized-name match, falling
    /// back to the exact-name search when the collection misses. Returns null when nothing matches.
    /// </summary>
    Task<ScryfallCard?> ResolveSingleAsync(string cardName, CancellationToken cancellationToken);
}
