using System.Data.Common;
using DeckFlow.Core.Knowledge;

namespace DeckFlow.Web.Services.Harvest;

/// <summary>Provides the Postgres board-role summary maintenance operations.</summary>
public interface IBoardRoleSummaryMaintenance
{
    /// <summary>Gets whether the configured provider can rebuild the board-role summary.</summary>
    bool IsSupported { get; }
    /// <summary>Reserves the rebuild transaction, returning null when another rebuild holds its lock.</summary>
    Task<BoardRoleSummaryBuildHandle?> BeginAsync(CancellationToken cancellationToken);
    /// <summary>Rebuilds and publishes the summary in the reserved transaction while reporting progress.</summary>
    Task<BoardRoleSummaryBuildOutcome> RunMaintenanceAsync(
        BoardRoleSummaryBuildHandle handle, Guid runId,
        Func<BoardRoleSummaryBuildProgress, CancellationToken, Task> heartbeat, CancellationToken cancellationToken);
    /// <summary>Cancels a reserved rebuild and records its terminal outcome.</summary>
    Task<BoardRoleSummaryBuildOutcome> CancelAsync(BoardRoleSummaryBuildHandle handle, Guid runId);
    /// <summary>Records a rejected build in the same transaction as its refused maintenance run.</summary>
    Task RecordRejectionAsync(DbTransaction transaction, Guid runId, string reason, CancellationToken cancellationToken);
    /// <summary>Checks whether the maintenance run committed a successful build.</summary>
    Task<bool> HasSucceededAsync(Guid runId, CancellationToken cancellationToken);
    /// <summary>Gets the latest successful build record for the maintenance run, if one exists.</summary>
    Task<BoardRoleSummaryBuildRecord?> GetSucceededBuildAsync(Guid runId, CancellationToken cancellationToken);
    /// <summary>Gets the latest successful build completion time for the nightly due check.</summary>
    Task<DateTime?> GetLatestSucceededEndUtcAsync(CancellationToken cancellationToken);
    /// <summary>Gets the latest non-rejected rebuild record, if any.</summary>
    Task<BoardRoleSummaryBuildRecord?> GetLatestNonRejectedBuildAsync(CancellationToken cancellationToken);

    /// <summary>Gets up to the requested number of recent build records for operators.</summary>
    Task<IReadOnlyList<BoardRoleSummaryBuildRecord>> GetRecentBuildsAsync(int limit, CancellationToken cancellationToken);
}
