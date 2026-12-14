namespace DeckFlow.Core.Content;

/// <summary>
/// Stores Scryfall Oracle tags for creator deck cards.
/// </summary>
public interface ICreatorCardTagCache
{
    /// <summary>Counts cached rows fetched at or after the given instant.</summary>
    /// <param name="sinceUtc">Inclusive lower bound for the fetch timestamp.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of matching rows.</returns>
    Task<int> CountFetchedSinceAsync(DateTimeOffset sinceUtc, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns cached tags for the requested names fetched at or after the cutoff, keyed case-insensitively.
    /// </summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetAsync(
        IReadOnlyCollection<string> cardNames,
        DateTimeOffset freshSinceUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores non-empty tags and replaces any previous result for the card.
    /// </summary>
    Task SaveAsync(
        string cardName,
        IReadOnlyList<string> tags,
        DateTimeOffset fetchedUtc,
        CancellationToken cancellationToken = default);
}
