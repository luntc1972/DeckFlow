namespace DeckFlow.Core.Integration;

/// <summary>
/// Queries EDH Top 16 for commander metagame entries used by cEDH analysis.
/// </summary>
public interface IEdhTop16Client
{
    /// <summary>
    /// Searches EDH Top 16 tournament entries for a commander using the supplied metagame filters.
    /// </summary>
    /// <param name="commanderName">Commander name to search.</param>
    /// <param name="timePeriod">EDH Top 16 time window to query.</param>
    /// <param name="sortBy">Sort order for returned entries.</param>
    /// <param name="minEventSize">Minimum tournament size to include.</param>
    /// <param name="maxStanding">Highest allowed final standing; null leaves standing unbounded.</param>
    /// <param name="count">Maximum number of entries to return.</param>
    /// <param name="cancellationToken">Token used to cancel the EDH Top 16 request.</param>
    /// <returns>A read-only list of EDH Top 16 entry rows for the commander.</returns>
    Task<IReadOnlyList<EdhTop16Entry>> SearchCommanderEntriesAsync(
        string commanderName,
        CedhMetaTimePeriod timePeriod,
        CedhMetaSortBy sortBy,
        int minEventSize,
        int? maxStanding,
        int count,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the top named cEDH archetypes from the global EDH Top 16 metagame query.
    /// </summary>
    /// <param name="count">Maximum number of archetypes to return.</param>
    /// <param name="cancellationToken">Token used to cancel the EDH Top 16 request.</param>
    /// <returns>A read-only list of named archetype entries.</returns>
    Task<IReadOnlyList<EdhTop16Entry>> GetTopArchetypesAsync(int count, CancellationToken cancellationToken = default);
}
