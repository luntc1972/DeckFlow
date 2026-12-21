namespace DeckFlow.Core.Integration.Scryfall;

/// <summary>
/// Fetches community-curated oracle tags from Scryfall Tagger for a given card.
/// </summary>
public interface IScryfallTaggerLookupService
{
    /// <summary>
    /// Looks up oracle/functional tags for the supplied card name via the Scryfall Tagger GraphQL endpoint.
    /// </summary>
    Task<IReadOnlyList<string>> LookupOracleTagsAsync(string cardName, CancellationToken cancellationToken = default);
}
