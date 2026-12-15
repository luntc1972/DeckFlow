namespace DeckFlow.Core.Content;

/// <summary>Stores deck selections, manually added decks, skips, and metrics for a creator.</summary>
public interface ICreatorDeckCurationStore
{
    /// <summary>Lists the creator's persisted deck selections.</summary>
    Task<IReadOnlyList<CreatorDeckSelection>> GetSelectionsAsync(string slug, CancellationToken cancellationToken = default);

    /// <summary>Sets or clears the inclusion override and returns false if the cache row is missing.</summary>
    Task<bool> SetIncludedOverrideAsync(string slug, string deckId, bool? included, CancellationToken cancellationToken = default);

    /// <summary>Replaces automatic reasons for matching cached decks while preserving owner overrides.</summary>
    Task ReplaceAutoExclusionsAsync(string slug, IReadOnlyList<(string Platform, string DeckId, string Reason)> reasons, CancellationToken cancellationToken = default);

    /// <summary>Lists decks added manually by the creator.</summary>
    Task<IReadOnlyList<CreatorManualDeck>> GetManualDecksAsync(string slug, CancellationToken cancellationToken = default);

    /// <summary>Adds a manual deck and its cache row. Returns false if the cache row has a conflicting platform.</summary>
    Task<bool> AddManualDeckAsync(string slug, CreatorDeckCacheEntry entry, string deckUrl, CancellationToken cancellationToken = default);

    /// <summary>Removes a manual deck and its cache row if no account retains membership. Returns false if the manual row is missing.</summary>
    Task<bool> RemoveManualDeckAsync(string slug, string deckId, CancellationToken cancellationToken = default);

    /// <summary>Refreshes the cache for an existing manual deck. Returns false when the matching manual row is missing.</summary>
    Task<bool> RefreshManualDeckAsync(string slug, CreatorDeckCacheEntry entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces or merges skipped observations for an account. Pass an empty username for manual observations.
    /// Returns false if the account or any submitted manual deck no longer exists.
    /// </summary>
    Task<bool> ReplaceSkippedForAccountAsync(string slug, string platform, string username, IReadOnlyList<CreatorSkippedDeck> skipped, bool merge, CancellationToken cancellationToken = default);

    /// <summary>Clears skipped observations for an attributed or manual cached deck and updates its name when supplied.</summary>
    Task MarkValidAsync(string slug, string platform, string deckId, string? name, CancellationToken cancellationToken = default);

    /// <summary>Lists the latest skipped observation for each platform and deck identifier.</summary>
    Task<IReadOnlyList<CreatorSkippedDeck>> GetSkippedAsync(string slug, CancellationToken cancellationToken = default);

    /// <summary>Replaces the creator's metrics with values that still match cached decks.</summary>
    Task ReplaceDeckMetricsAsync(string slug, IReadOnlyList<CreatorDeckMetricValue> values, CancellationToken cancellationToken = default);

    /// <summary>Lists measured values and their cached deck platforms for the creator.</summary>
    Task<IReadOnlyList<CreatorDeckMetricValue>> GetDeckMetricsAsync(string slug, CancellationToken cancellationToken = default);
}
