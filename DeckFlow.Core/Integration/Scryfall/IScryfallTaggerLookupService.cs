namespace DeckFlow.Core.Integration.Scryfall;

/// <summary>
/// Looks up community-curated tags from the Scryfall <c>oracle_tags</c> bulk index.
/// </summary>
public interface IScryfallTaggerLookupService
{
    /// <summary>
    /// Looks up oracle/functional tags for the supplied card name.
    /// </summary>
    Task<IReadOnlyList<string>> LookupOracleTagsAsync(string cardName, CancellationToken cancellationToken = default);
}
