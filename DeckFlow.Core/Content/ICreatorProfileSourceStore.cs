namespace DeckFlow.Core.Content;

/// <summary>
/// Persists creator profile-source mappings keyed by creator slug.
/// </summary>
public interface ICreatorProfileSourceStore
{
    /// <summary>
    /// Ensures the creator profile-source schema exists.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task EnsureSchemaAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates a creator profile-source row keyed by slug.
    /// </summary>
    /// <param name="source">Creator profile-source row to insert or update.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task UpsertAsync(CreatorProfileSource source, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets a creator profile-source row by slug.
    /// </summary>
    /// <param name="slug">Creator slug.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The creator profile-source row when found; otherwise <see langword="null"/>.</returns>
    Task<CreatorProfileSource?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stamps the creator-level crawl freshness marker without rewriting curated weight data.
    /// </summary>
    /// <param name="slug">Creator slug.</param>
    /// <param name="whenUtc">UTC timestamp to persist.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task SetLastCrawledAsync(string slug, DateTimeOffset whenUtc, CancellationToken cancellationToken = default);

    /// <summary>Lists a builder's accounts with the primary first and the others ordered by when they were added.</summary>
    Task<IReadOnlyList<CreatorProfileAccount>> ListAccountsAsync(string slug, CancellationToken cancellationToken = default);

    /// <summary>Adds an account to an existing builder. Throws if the builder is missing or the account already exists.</summary>
    Task AddAccountAsync(CreatorProfileAccount account, CancellationToken cancellationToken = default);

    /// <summary>Changes the primary account, clears its crawl stamp, and removes the prior identity's deck memberships.</summary>
    Task ReplacePrimaryAccountAsync(string slug, string platform, string username, string? profileUrl, CancellationToken cancellationToken = default);

    /// <summary>Removes an account and its deck memberships, promoting the earliest remaining account if needed.</summary>
    /// <returns>Whether an account row was removed.</returns>
    Task<bool> RemoveAccountAsync(string slug, string platform, string username, CancellationToken cancellationToken = default);

    /// <summary>Sets the account freshness stamp, or clears it when the timestamp is null.</summary>
    Task SetAccountLastCrawledAsync(string slug, string platform, string username, DateTimeOffset? whenUtc, CancellationToken cancellationToken = default);

    /// <summary>Clears all account crawl stamps for a builder.</summary>
    Task ClearAccountsLastCrawledAsync(string slug, CancellationToken cancellationToken = default);

    /// <summary>Lists all builders and their accounts in slug order.</summary>
    Task<IReadOnlyList<CreatorProfileBuilderSummary>> ListBuildersAsync(CancellationToken cancellationToken = default);

    /// <summary>Deletes profile-source rows belonging to a resolved creator identity.</summary>
    Task<int> DeleteByCreatorAsync(CreatorIdentity identity, CancellationToken cancellationToken = default);
}
