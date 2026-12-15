namespace DeckFlow.Core.Content;

/// <summary>
/// Persists creator-scoped cached Archidekt deck payloads keyed by creator slug and deck id.
/// </summary>
public interface ICreatorDeckCacheStore
{
    /// <summary>
    /// Ensures the creator deck-cache schema exists.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task EnsureSchemaAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates a cached deck row.
    /// </summary>
    /// <param name="entry">Cached deck row to insert or update.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task UpsertAsync(CreatorDeckCacheEntry entry, CancellationToken cancellationToken = default);

    /// <summary>Gets cached deck counts keyed by creator slug, excluding suppressed creators.</summary>
    Task<IReadOnlyDictionary<string, int>> CountByCreatorAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets all cached decks for a creator slug.
    /// </summary>
    /// <param name="creatorSlug">Creator slug.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Creator-scoped cached deck rows.</returns>
    Task<IReadOnlyList<CreatorDeckCacheEntry>> GetByCreatorAsync(string creatorSlug, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the stored canonical content hash for a creator/deck pair.
    /// </summary>
    /// <param name="creatorSlug">Creator slug.</param>
    /// <param name="deckId">Deck identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The stored canonical content hash when the row exists; otherwise <see langword="null"/>.</returns>
    Task<string?> GetContentHashAsync(string creatorSlug, string deckId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes cached decks for a creator except those with the supplied deck identifiers.
    /// </summary>
    /// <param name="creatorSlug">Creator slug whose cache rows are reconciled.</param>
    /// <param name="keepDeckIds">Deck identifiers that remain in the cache.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of deleted cache rows.</returns>
    Task<int> DeleteExceptAsync(string creatorSlug, IReadOnlyCollection<string> keepDeckIds, CancellationToken cancellationToken = default);

    /// <summary>Gets the accounts that list cached decks for the creator.</summary>
    Task<IReadOnlyList<CreatorDeckMembership>> GetMembershipsAsync(string creatorSlug, CancellationToken cancellationToken = default);

    /// <summary>Attributes legacy cache rows to the primary account.</summary>
    Task ClaimLegacyRowsAsync(string creatorSlug, string primaryPlatform, string primaryUsername, CancellationToken cancellationToken = default);

    /// <summary>Writes a deck and its membership when the account and the existing deck platform permit it.</summary>
    Task<bool> UpsertForAccountAsync(CreatorDeckCacheEntry entry, string accountUsername, CancellationToken cancellationToken = default);

    /// <summary>Attributes cached decks on the supplied platform to the account without updating deck contents.</summary>
    Task AttributeAsync(string creatorSlug, string platform, string accountUsername, IReadOnlyCollection<string> deckIds, CancellationToken cancellationToken = default);

    /// <summary>Removes unlisted memberships for the account and returns the number of orphaned decks deleted.</summary>
    Task<int> PruneAccountAsync(string creatorSlug, string platform, string accountUsername, IReadOnlyCollection<string> keepDeckIds, CancellationToken cancellationToken = default);

    /// <summary>Deletes cached decks belonging to a resolved creator identity.</summary>
    Task<int> DeleteByCreatorAsync(CreatorIdentity identity, CancellationToken cancellationToken = default);
}
