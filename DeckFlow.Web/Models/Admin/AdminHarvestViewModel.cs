using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Harvest;

namespace DeckFlow.Web.Models.Admin;

/// <summary>
/// View model for /Admin/Harvest. Bundles the current schedule snapshot, active run,
/// recent runs, operator banner, and HARV-06 stats payload.
/// </summary>
public sealed record AdminHarvestViewModel
{
    /// <summary>The element id of the Rate disclosure.</summary>
    public const string RatePanel = "harvest-rate-card";

    /// <summary>The element id of the Maintenance disclosure.</summary>
    public const string MaintenancePanel = "harvest-maintenance";

    /// <summary>The element id of the BoardRole disclosure.</summary>
    public const string BoardRolePanel = "board-role-rebuild-schedule";

    /// <summary>The element id of the Import disclosure.</summary>
    public const string ImportPanel = "harvest-import-panel";

    /// <summary>Gets the disclosure to open after a form submission.</summary>
    public string? OpenPanel { get; init; }

    /// <summary>Gets the time used to describe maintenance progress.</summary>
    public DateTimeOffset MaintenanceAsOfUtc { get; init; }

    /// <summary>Current or most recent retention-maintenance operation.</summary>
    public HarvestMaintenanceStatus Maintenance { get; init; } = HarvestMaintenanceStatus.Idle;

    /// <summary>Gets whether to offer the rebuild action for the configured provider.</summary>
    public bool SupportsBoardRoleSummaryRebuild { get; init; }

    /// <summary>Gets the persisted nightly rebuild settings, when available.</summary>
    public BoardRoleSummaryScheduleSnapshot? BoardRoleSummarySchedule { get; init; }

    /// <summary>Gets the end time of the last successful rebuild.</summary>
    public DateTime? LastSuccessfulBoardRoleSummaryRebuildUtc { get; init; }

    /// <summary>Gets recent rebuild outcomes for display on the harvest admin page.</summary>
    public IReadOnlyList<BoardRoleSummaryBuildRecord> RecentBoardRoleSummaryBuilds { get; init; } = [];

    /// <summary>Gets the latest rebuild if it failed, ignoring refused attempts.</summary>
    public BoardRoleSummaryBuildRecord? LastFailedBoardRoleSummaryRebuild { get; init; }

    /// <summary>Default number of harvested commander rows shown per page.</summary>
    public const int DefaultDeckPageSize = 25;

    /// <summary>Allowed manual job durations in seconds.</summary>
    public static readonly int[] AllowedDurationSeconds = { 900, 1800, 3600 };
    /// <summary>Allowed automatic harvest intervals in hours.</summary>
    public static readonly int[] AllowedIntervalHours = { 2, 4, 8, 24 };

    /// <summary>Allowed operator-selected Archidekt request rates per minute.</summary>
    public static readonly int[] AllowedRatesPerMinute = { 5, 10, 20 };

    /// <summary>Server-owned valid update intervals; 06-09's CHECK is the storage-side copy.</summary>
    public static readonly IReadOnlyList<int> AllowedUpdateIntervalMinutes = [15, 30, 60, 120];

    /// <summary>Server-owned valid run kinds; this allow-list is the only source of valid kinds.</summary>
    public static readonly IReadOnlyList<HarvestRunKind> AllowedRunKinds = [HarvestRunKind.Bulk, HarvestRunKind.Update];

    /// <summary>Returns the one posted format for a valid run kind token.</summary>
    public static string RunKindToken(HarvestRunKind kind) => kind.ToString().ToLowerInvariant();

    /// <summary>Run kinds offered by the form from the server's only valid-kind allow-list.</summary>
    public IReadOnlyList<HarvestRunKind> RunKindOptions { get; init; } = AllowedRunKinds;

    /// <summary>Update intervals offered by the operator form.</summary>
    public IReadOnlyList<int> UpdateIntervalOptions { get; init; } = AllowedUpdateIntervalMinutes;

    /// <summary>Server-owned update cap, derived from the server duration rather than a posted value.</summary>
    public static int UpdateRunCapMinutes => (int)ArchidektCacheJobService.UpdateRunDuration.TotalMinutes;

    /// <summary>Current persisted harvest schedule settings.</summary>
    public required HarvestScheduleSnapshot Schedule { get; init; }

    /// <summary>Current persisted update-harvest schedule settings.</summary>
    public required HarvestUpdateScheduleSnapshot UpdateSchedule { get; init; }

    /// <summary>Currently active harvest run, if one is in progress.</summary>
    public HarvestRunRow? ActiveRun { get; init; }

    /// <summary>Recent harvest runs shown in the admin console.</summary>
    public IReadOnlyList<HarvestRunRow> RecentRuns { get; init; } = Array.Empty<HarvestRunRow>();

    /// <summary>Processed harvested commanders for the current admin grid page.</summary>
    public IReadOnlyList<HarvestedCommanderRow> HarvestedCommanders { get; init; } = Array.Empty<HarvestedCommanderRow>();

    /// <summary>One-based page number currently rendered by the harvested-commanders grid.</summary>
    public int DeckPage { get; init; } = 1;

    /// <summary>Number of harvested commander rows requested per page.</summary>
    public int DeckPageSize { get; init; } = DefaultDeckPageSize;

    /// <summary>Total distinct processed commanders available to the harvested-commanders grid.</summary>
    public int DeckTotalCount { get; init; }

    /// <summary>Total page count for the harvested-commanders grid, with an empty result still yielding page 1.</summary>
    public int DeckTotalPages => (int)Math.Ceiling((double)Math.Max(DeckTotalCount, 1) / Math.Max(DeckPageSize, 1));

    /// <summary>Last operator-facing status banner shown by the admin console.</summary>
    public string? LastBanner { get; init; }

    /// <summary>Whether the last operator-facing banner represents an error.</summary>
    public bool LastBannerIsError { get; init; }

    /// <summary>Whether the last banner conveys informational feedback.</summary>
    public bool LastBannerIsInfo { get; init; }

    /// <summary>Selectable harvest interval options in hours.</summary>
    public IReadOnlyList<int> IntervalOptions { get; init; } = AllowedIntervalHours;

    /// <summary>Selectable Archidekt request rates per minute.</summary>
    public IReadOnlyList<int> RateOptions { get; init; } = AllowedRatesPerMinute;

    /// <summary>Current Archidekt request rate per minute.</summary>
    public int RatePerMinute { get; init; } = ArchidektThrottle.MaxRatePerMinute;

    /// <summary>Maximum Archidekt request rate per minute allowed by code.</summary>
    public int RateCeilingPerMinute => ArchidektThrottle.MaxRatePerMinute;

    /// <summary>Most recent UTC instant when Archidekt rate limiting paused schedules.</summary>
    public DateTimeOffset? RateLimitedUtc { get; init; }

    /// <summary>Selectable manual job duration options in seconds.</summary>
    public IReadOnlyList<int> DurationOptions { get; init; } = AllowedDurationSeconds;

    /// <summary>Aggregated harvest statistics for the admin dashboard.</summary>
    public HarvestStatsPayload? Stats { get; init; }
}
