using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;

namespace DeckFlow.Web.Services;

/// <summary>
/// Persists category observations and URL-import processing metadata.
/// </summary>
public interface ICategoryObservationWriter
{
    /// <summary>
    /// Persists URL-import observations atomically unless the deck is archived.
    /// </summary>
    /// <param name="url">Archidekt deck URL.</param>
    /// <param name="entries">Imported deck entries.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Whether the deck was archived and the import refused.</returns>
    Task<UrlImportPersistResult> PersistUrlImportDeckAsync(string url, IReadOnlyList<DeckFlow.Core.Models.DeckEntry> entries, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores category observations discovered during lookup or harvest work.
    /// </summary>
    /// <param name="source">Source that produced the category observations.</param>
    /// <param name="cardName">Card name associated with the observations.</param>
    /// <param name="categories">Category names to persist.</param>
    /// <param name="quantity">Observed card quantity for the deck slot.</param>
    /// <param name="board">Board where the card was observed.</param>
    /// <param name="deckCountIncrement">Amount to add to deck-level processed counts.</param>
    /// <param name="cancellationToken">Token used to cancel persistence.</param>
    Task PersistObservedCategoriesAsync(string source, string cardName, IReadOnlyList<string> categories, int quantity = 1, string board = "mainboard", int deckCountIncrement = 0, CancellationToken cancellationToken = default);
    /// <summary>
    /// Marks an imported deck as processed for cache accounting.
    /// </summary>
    /// <param name="deckId">External deck identifier to mark processed.</param>
    /// <param name="commanderName">Commander name associated with the processed deck, when known.</param>
    /// <param name="cancellationToken">Token used to cancel the update.</param>
    [Obsolete("Use the ArchidektDeckMetadata overload; this one silently discards captured metadata.")]
    Task MarkUrlDeckProcessedAsync(string deckId, string? commanderName, CancellationToken cancellationToken = default);
    /// <summary>
    /// Marks a URL-imported deck as processed while preserving importer-captured metadata.
    /// </summary>
    Task MarkUrlDeckProcessedAsync(string deckId, string? commanderName, ArchidektDeckMetadata? metadata, CancellationToken cancellationToken = default);
    /// <summary>Removes persisted rows for a rejected URL deck.</summary>
    Task RejectUrlDeckAsync(string urlSource, string deckId, string? commanderName, ArchidektDeckMetadata? metadata, string skipReason, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();
}
