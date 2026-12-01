using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace DeckFlow.Web.Services.Harvest;

/// <summary>Processed commander aggregate row displayed in the admin harvested-commanders grid.</summary>
public sealed record HarvestedCommanderRow(string CommanderName, int DeckCount, string? LastProcessedUtc);

/// <summary>
/// Full HARV-06 stats payload (D-16). Count fields come from a 60-second cache refreshed in the background and marked stale on harvest_runs writes (D-13);
/// recent runs, scheduled-run times and health are read on each request.
/// <param name="TotalDecks">Total processed decks.</param>
/// <param name="TotalDecks30d">Processed decks in the last 30 days.</param>
/// <param name="QueuedDeckCount">Current queued deck count.</param>
/// <param name="DistinctCommanderCount">Count of processed commanders.</param>
/// <param name="TotalObservations">Total card observations.</param>
/// <param name="RecentRuns">Recent harvest run history.</param>
/// <param name="DatabaseSizeBytes">Optional database size.</param>
/// <param name="LastBulkScheduledSuccessUtc">Last successful scheduled bulk run.</param>
/// <param name="NextBulkScheduledUtc">Next expected bulk schedule run.</param>
/// <param name="LastUpdateScheduledSuccessUtc">Last successful scheduled update run.</param>
/// <param name="NextUpdateScheduledUtc">Next expected update schedule run.</param>
/// <param name="Health">Derived harvest health signals.</param>
/// </summary>
public sealed record HarvestStatsPayload(
    int TotalDecks,
    int TotalDecks30d,
    int QueuedDeckCount,
    int DistinctCommanderCount,
    int TotalObservations,
    IReadOnlyList<HarvestRunRow> RecentRuns,
    long? DatabaseSizeBytes,
    DateTimeOffset? LastBulkScheduledSuccessUtc,
    DateTimeOffset? NextBulkScheduledUtc,
    DateTimeOffset? LastUpdateScheduledSuccessUtc,
    DateTimeOffset? NextUpdateScheduledUtc,
    HarvestHealthSignals Health)
{
    /// <summary>Counts from skipped deck_queue rows; unrecorded covers skips older than the skip_reason column.</summary>
    public IReadOnlyDictionary<string, int> SkipReasonCounts { get; init; } = ReadOnlyDictionary<string, int>.Empty;
}

/// <summary>Reasons that the harvest backlog requires operator attention.</summary>
public enum HarvestBacklogReason
{
    /// <summary>Backlog is within configured thresholds; no flag shown.</summary>
    None,

    /// <summary>Queued deck count exceeds the configured floor.</summary>
    AboveFloor,

    /// <summary>The backlog grew (enqueued exceeded drained) on enough consecutive qualifying runs.</summary>
    Growing,

    /// <summary>Both the floor and the consecutive-growth condition are met.</summary>
    AboveFloorAndGrowing
}

/// <summary>Derived harvest-health values displayed by the admin overview.</summary>
public sealed record HarvestHealthSignals(
    HarvestBacklogReason BacklogReason,
    int BacklogFloor,
    int BacklogGrowthRunCount,
    int ZeroDiscoveryStreak,
    bool ZeroDiscoveryStreakCapped)
{
    /// <summary>Gets whether there is a reason to flag the backlog.</summary>
    public bool BacklogFlagged => BacklogReason != HarvestBacklogReason.None;
}
