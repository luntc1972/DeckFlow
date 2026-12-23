namespace DeckFlow.Web.Services.Harvest;

/// <summary>Persists the operator's nightly board-role summary schedule.</summary>
public interface IBoardRoleSummaryScheduleStore
{
    /// <summary>Creates and seeds the schedule if it does not exist.</summary>
    Task EnsureSchemaAsync(CancellationToken cancellationToken = default);

    /// <summary>Reads the current schedule from the database.</summary>
    Task<BoardRoleSummaryScheduleSnapshot> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>Saves the schedule and sets its effective time when starting a new cadence.</summary>
    Task SaveAsync(bool enabled, int utcHour, DateTimeOffset now, CancellationToken cancellationToken = default);
}
