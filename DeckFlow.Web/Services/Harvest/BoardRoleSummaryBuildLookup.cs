using DeckFlow.Core.Knowledge;

namespace DeckFlow.Web.Services.Harvest;

internal static class BoardRoleSummaryBuildLookup
{
    internal static async Task<BoardRoleSummaryBuildRecord> ReadSucceededRebuildAsync(
        IBoardRoleSummaryMaintenance rebuild, Guid runId, CancellationToken cancellationToken)
    {
        // Success has already been confirmed for this run. Newer builds may have displaced its record.
        var limit = 10;
        while (true)
        {
            var builds = await rebuild.GetRecentBuildsAsync(limit, cancellationToken).ConfigureAwait(false);
            var record = builds.FirstOrDefault(build => build.MaintenanceRunId == runId && build.Status == BoardRoleSummaryBuildStatus.Succeeded);
            if (record is not null) return record;
            if (builds.Count < limit || limit == int.MaxValue)
                throw new InvalidOperationException($"The succeeded board-role summary build for maintenance run {runId} was not found.");

            limit = (int)Math.Min((long)limit * 2, int.MaxValue);
        }
    }
}
