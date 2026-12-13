using System.Data.Common;

namespace DeckFlow.Web.Services.Harvest;

/// <summary>Persists maintenance runs across process restarts.</summary>
public interface IHarvestMaintenanceRunStore
{
    /// <summary>Creates the schema and interrupts runs from the previous process.</summary>
    Task EnsureSchemaAsync(CancellationToken cancellationToken = default);
    /// <summary>Records an accepted start.</summary>
    Task InsertAsync(HarvestMaintenanceStatus status, CancellationToken cancellationToken = default);
    /// <summary>Atomically records a refused rebuild and its rejected build record.</summary>
    Task InsertRefusedRebuildAsync(HarvestMaintenanceStatus status, Func<DbTransaction, CancellationToken, Task> recordRejection, CancellationToken cancellationToken = default);
    /// <summary>Repairs terminal run state and summary row counts from successful PostgreSQL builds.</summary>
    Task ReconcileBoardRoleSummaryAsync(IBoardRoleSummaryMaintenance rebuild, CancellationToken cancellationToken = default);
    /// <summary>Updates progress while preserving terminal states.</summary>
    Task SaveAsync(HarvestMaintenanceStatus status, CancellationToken cancellationToken = default);
    /// <summary>Returns the latest relevant run, preferring active or interrupted runs over refusals.</summary>
    Task<HarvestMaintenanceStatus?> GetLatestAsync(CancellationToken cancellationToken = default);
}
