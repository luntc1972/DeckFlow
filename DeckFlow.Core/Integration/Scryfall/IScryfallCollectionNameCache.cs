namespace DeckFlow.Core.Integration.Scryfall;

/// <summary>
/// Stores individual Scryfall <c>cards/collection</c> results keyed by name identifier, so resolvers
/// can share a host-supplied cache without depending on its implementation.
/// </summary>
public interface IScryfallCollectionNameCache
{
    /// <summary>
    /// Attempts to read a cached name-identifier entry.
    /// </summary>
    /// <param name="identifier">The single-face name identifier submitted to <c>cards/collection</c>.</param>
    /// <param name="card">
    /// The cached card for a positive entry, or <c>null</c> for a cached collection miss (a negative entry).
    /// </param>
    /// <returns>
    /// <c>true</c> when an entry exists, including a negative entry whose <paramref name="card"/> is <c>null</c>;
    /// <c>false</c> when nothing is cached (a cache miss) or the cache is disabled.
    /// </returns>
    bool TryGetName(string identifier, out ScryfallCard? card);

    /// <summary>
    /// Stores a successful name-identifier result.
    /// </summary>
    /// <param name="identifier">The single-face name identifier submitted to <c>cards/collection</c>.</param>
    /// <param name="card">The card Scryfall returned for the identifier.</param>
    void SetNamePositive(string identifier, ScryfallCard card);

    /// <summary>
    /// Stores a name identifier that Scryfall explicitly reported as not found.
    /// </summary>
    /// <param name="identifier">The single-face name identifier submitted to <c>cards/collection</c>.</param>
    void SetNameCollectionMiss(string identifier);
}
