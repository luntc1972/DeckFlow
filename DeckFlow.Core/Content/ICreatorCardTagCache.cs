namespace DeckFlow.Core.Content;

/// <summary>
/// Stores Scryfall Oracle tags for creator deck cards.
/// </summary>
public interface ICreatorCardTagCache
{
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
