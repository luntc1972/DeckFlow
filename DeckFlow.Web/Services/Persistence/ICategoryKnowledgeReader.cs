using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Reporting;

namespace DeckFlow.Web.Services;

/// <summary>
/// Reads stored category observations and deck counts.
/// </summary>
public interface ICategoryKnowledgeReader
{
    /// <summary>
    /// Returns stored category observations for a card, optionally narrowed to one board.
    /// </summary>
    /// <param name="cardName">Card name to query.</param>
    /// <param name="boardFilter">Optional board name used to filter observations.</param>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    /// <returns>The matching category observation rows for the card.</returns>
    Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default);
    /// <summary>Returns all card-category observations from decks led by the specified commander.</summary>
    Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, CancellationToken cancellationToken = default);
    /// <summary>Returns at most maxRows + 1 filtered commander rows, in aggregate order.</summary>
    Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, int maxRows, CancellationToken cancellationToken = default);
    /// <summary>Returns distinct deck counts grouped by canonical category, excluding blank categories.</summary>
    Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsForCommanderAsync(string commanderName, CancellationToken cancellationToken = default);
    /// <summary>
    /// Returns filtered commander rows plus the deck counts derived from them. The default runs the two reads above;
    /// a store backed by one database overrides it to load the rows only once.
    /// </summary>
    async Task<CommanderCategoryKnowledge> GetCommanderCategoryKnowledgeAsync(string commanderName, CancellationToken cancellationToken = default)
        => new(
            await GetCategoryRowsForCommanderAsync(commanderName, cancellationToken),
            await GetCategoryDeckCountsForCommanderAsync(commanderName, cancellationToken));
    /// <summary>
    /// Returns the number of decks already processed by the category cache.
    /// </summary>
    Task<int> GetProcessedDeckCountAsync(CancellationToken cancellationToken = default);
    /// <summary>Returns the count of processed decks led by the specified commander.</summary>
    Task<int> GetCommanderDeckCountAsync(string commanderName, CancellationToken cancellationToken = default);
    /// <summary>
    /// Returns cached category names for a card.
    /// </summary>
    /// <param name="cardName">Card name to query.</param>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    Task<IReadOnlyList<string>> GetCategoriesAsync(string cardName, CancellationToken cancellationToken = default);
    /// <summary>
    /// Returns cached per-category deck counts for a card, keyed by canonical category label.
    /// PostgreSQL uses counts from the last completed board-role rebuild when available and falls back to live counts otherwise.
    /// </summary>
    /// <param name="cardName">Card name to query.</param>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsAsync(string cardName, CancellationToken cancellationToken = default);
    /// <summary>
    /// Returns cached category names for many cards in a single round-trip. Prefer this over calling
    /// <see cref="GetCategoriesAsync"/> in a loop: a per-card loop over a full decklist issues one
    /// database query per card, which can exhaust a request timeout on a large deck. The result is
    /// keyed by the original requested name (case-insensitive) and every distinct name gets an entry.
    /// </summary>
    /// <param name="cardNames">Card names to resolve.</param>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(IReadOnlyCollection<string> cardNames, CancellationToken cancellationToken = default);

    /// <summary>Returns category names narrowed by caller-supplied noise-reduction limits.</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(IReadOnlyCollection<string> cardNames, CategoryLookupOptions options, CancellationToken cancellationToken = default);

    /// <summary>Gets qualifying canonical roles for each requested card on the specified board.</summary>
    /// <param name="cardNames">Card names to resolve.</param>
    /// <param name="board">Board whose deck appearances are counted.</param>
    /// <param name="options">Optional board-role thresholds.</param>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    /// <returns>Roles by requested name, using case-insensitive keys and empty lists for cards without qualifying roles.</returns>
    Task<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>> GetBoardRolesForNamesAsync(
        IReadOnlyCollection<string> cardNames,
        string board,
        CategoryLookupOptions? options = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns deck-level totals for a card, optionally narrowed to one board.
    /// Published PostgreSQL totals reflect the last completed board-role rebuild.
    /// </summary>
    /// <param name="cardName">Card name to total.</param>
    /// <param name="boardFilter">Optional board name used to filter deck totals.</param>
    /// <param name="cancellationToken">Token used to cancel the totals query.</param>
    /// <returns>The aggregate deck totals for the requested card.</returns>
    Task<CardDeckTotals> GetCardDeckTotalsAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default);
}
