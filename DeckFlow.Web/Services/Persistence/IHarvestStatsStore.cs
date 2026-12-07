using DeckFlow.Core.Knowledge;
using DeckFlow.Web.Services.Harvest;
using System.Collections.ObjectModel;

namespace DeckFlow.Web.Services;

/// <summary>
/// Reads harvest statistics and processed commander summaries.
/// </summary>
public interface IHarvestStatsStore
{
    /// <summary>
    /// Returns the total number of processed decks across the category cache.
    /// </summary>
    Task<int> GetTotalProcessedDeckCountAsync(CancellationToken cancellationToken = default);
    /// <summary>
    /// Returns the number of processed, non-skipped decks with last_checked_utc at or after a UTC cutoff.
    /// </summary>
    /// <param name="cutoffUtc">UTC cutoff used to filter processed deck rows.</param>
    /// <param name="cancellationToken">Token used to cancel the count query.</param>
    Task<int> GetTotalProcessedDeckCountSinceAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default);
    /// <summary>Returns skipped deck counts grouped by their recorded reason.</summary>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    Task<IReadOnlyDictionary<string, int>> GetSkipReasonCountsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyDictionary<string, int>>(new ReadOnlyDictionary<string, int>(new Dictionary<string, int>()));
    /// <summary>
    /// Returns the total number of stored card-category observations.
    /// </summary>
    Task<int> GetTotalObservationCountAsync(CancellationToken cancellationToken = default);
    /// <summary>
    /// Returns the number of queued decks not yet processed and not skipped.
    /// </summary>
    Task<int> GetUnprocessedCountAsync(CancellationToken cancellationToken = default);
    /// <summary>
    /// Returns the number of distinct commanders with processed decks.
    /// </summary>
    Task<int> GetDistinctProcessedCommanderCountAsync(CancellationToken cancellationToken = default);
    /// <summary>Returns a filtered page of processed commander summaries.</summary>
    Task<IReadOnlyList<HarvestedCommanderRow>> GetFilteredProcessedCommandersAsync(int page, int pageSize, CommanderGridQuery query, CancellationToken cancellationToken = default);
    /// <summary>Returns at most <paramref name="maxRows"/> filtered processed commander summaries in grid order.</summary>
    Task<IReadOnlyList<HarvestedCommanderRow>> GetAllFilteredProcessedCommandersAsync(CommanderGridQuery query, int maxRows, CancellationToken cancellationToken = default);
    /// <summary>Returns the number of filtered processed commander summaries.</summary>
    Task<int> GetFilteredProcessedCommanderCountAsync(CommanderGridQuery query, CancellationToken cancellationToken = default);
    /// <summary>
    /// Returns the database size in bytes for the configured provider, or null when it cannot be determined.
    /// </summary>
    /// <returns>The database size in bytes, or null when the size cannot be determined.</returns>
    Task<long?> GetDatabaseSizeBytesAsync(CancellationToken cancellationToken = default);
}
