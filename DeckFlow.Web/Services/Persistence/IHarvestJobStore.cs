using DeckFlow.Core.Knowledge;
using DeckFlow.Web.Services.Harvest;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Web.Services;

/// <summary>
/// Runs harvest sweeps, retention, and maintenance.
/// </summary>
public interface IHarvestJobStore
{
    /// <summary>Gets the currently eligible maintenance work, when supported by the store.</summary>
    Task<HarvestMaintenancePreview?> GetMaintenancePreviewAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<HarvestMaintenancePreview?>(null);
    /// <summary>Runs an operator-requested harvest maintenance operation.</summary>
    Task<HarvestMaintenanceOutcome> RunMaintenanceAsync(HarvestMaintenanceOperation operation, IProgress<DeckPruningProgress>? progress = null, Func<bool>? stopBeforeBatch = null, CancellationToken cancellationToken = default)
        // Why: a double that cannot run maintenance must not report a completed run.
        => Task.FromException<HarvestMaintenanceOutcome>(new NotSupportedException());

    /// <summary>
    /// Runs a bounded Archidekt cache sweep and persists observed categories.
    /// </summary>
    /// <param name="logger">Logger that receives sweep progress and diagnostics.</param>
    /// <param name="durationSeconds">Maximum sweep duration in seconds.</param>
    /// <param name="cancellationToken">Token used to cancel the sweep.</param>
    /// <param name="progress">Optional progress reporter for processed deck counts.</param>
    /// <returns>Aggregate results from the completed sweep.</returns>
    Task<ArchidektCacheRunResult> RunCacheSweepAsync(ILogger logger, int durationSeconds, CancellationToken cancellationToken = default, IProgress<int>? progress = null);
    /// <summary>
    /// Runs a bounded Archidekt update sweep and persists observed categories.
    /// </summary>
    /// <param name="logger">Logger that receives sweep progress and diagnostics.</param>
    /// <param name="durationSeconds">Maximum sweep duration in seconds.</param>
    /// <param name="cancellationToken">Token used to cancel the sweep.</param>
    /// <param name="progress">Optional progress reporter for processed deck counts.</param>
    /// <returns>Aggregate results from the completed update sweep.</returns>
    Task<ArchidektUpdateRunResult> RunUpdateSweepAsync(ILogger logger, int durationSeconds, CancellationToken cancellationToken = default, IProgress<int>? progress = null);
    /// <summary>Runs configured retention after a completed harvest.</summary>
    Task<DeckPruningResult?> RunPostHarvestRetentionAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<DeckPruningResult?>(null);
}
