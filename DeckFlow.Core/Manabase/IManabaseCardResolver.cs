using DeckFlow.Core.Models;

namespace DeckFlow.Core.Manabase;

/// <summary>
/// Resolves deck cards to normalized Scryfall card data for mana-base analysis. Implementations own
/// transport, batching and caching; this contract exposes only Core types.
/// </summary>
public interface IManabaseCardResolver
{
    /// <summary>
    /// Resolves the deck entries to a name/printing index, preferring an exact printing (set +
    /// collector number) so alternate and flavor names still resolve. Unresolved entries are
    /// simply absent from the index.
    /// </summary>
    /// <param name="deckCards">Deck entries to resolve; duplicates are de-duplicated by identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>An index whose per-card precedence is already stated.</returns>
    Task<ScryfallCardNameIndex> ResolveCardsAsync(
        IReadOnlyList<DeckEntry> deckCards,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves one card by name: an exact collection lookup, falling back to exact-name search.
    /// </summary>
    /// <param name="cardName">Card name to resolve.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The card, or null when nothing matches.</returns>
    Task<ScryfallCardData?> ResolveCardAsync(
        string cardName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Exact-name search fallback for a card the batch lookup missed. Distinct from
    /// <see cref="ResolveCardAsync"/>: it skips the collection lookup, so it is the repair path.
    /// </summary>
    /// <param name="cardName">Card name the batch missed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The card, or null when the search finds nothing.</returns>
    Task<ScryfallCardData?> SearchFallbackCardAsync(
        string cardName,
        CancellationToken cancellationToken = default);
}
