using System.Data.Common;
using DeckFlow.Core.Reporting;

namespace DeckFlow.Core.Knowledge;

public sealed partial class CategoryKnowledgeRepository
{
    /// <summary>
    /// Reserves a Postgres rebuild transaction. Returns null when another transaction holds the rebuild lock.
    /// Dispose the handle if run reservation or dispatch fails.
    /// </summary>
    public Task<BoardRoleSummaryBuildHandle?> BeginBoardRoleSummaryBuildAsync(CancellationToken cancellationToken = default)
        => _cardCategory.BeginBoardRoleSummaryBuildAsync(cancellationToken);

    /// <summary>
    /// Consumes a transaction reserved by this repository instance. The optional heartbeat runs before each work
    /// command and receives the build cancellation token. The outcome carries the durable build record when it can be resolved.
    /// </summary>
    public Task<BoardRoleSummaryBuildOutcome> RunBoardRoleSummaryBuildAsync(
        BoardRoleSummaryBuildHandle handle,
        Guid? runId,
        BoardRoleSummaryBuildOptions? options = null,
        Func<BoardRoleSummaryBuildProgress, CancellationToken, Task>? heartbeat = null,
        CancellationToken cancellationToken = default)
        => _cardCategory.RunBoardRoleSummaryBuildAsync(handle, runId, options, heartbeat, cancellationToken);

    /// <summary>Rolls back a reservation before dispatch and resolves its durable cancelled outcome.</summary>
    public Task<BoardRoleSummaryBuildOutcome> CancelBoardRoleSummaryBuildAsync(BoardRoleSummaryBuildHandle handle, Guid? runId)
        => _cardCategory.CancelBoardRoleSummaryBuildAsync(handle, runId);

    /// <summary>
    /// Records a rejected rebuild in the caller's active Postgres transaction for this knowledge database.
    /// Ensure the schema before starting the transaction, insert the refused maintenance run with the same run id,
    /// and commit both writes together.
    /// </summary>
    public Task<Guid> RecordRejectedBoardRoleSummaryBuildAsync(
        DbTransaction transaction,
        Guid runId,
        string reason,
        CancellationToken cancellationToken = default)
        => _cardCategory.RecordRejectedBoardRoleSummaryBuildAsync(transaction, runId, reason, cancellationToken);

    /// <summary>Returns whether the maintenance run has any successful rebuild record.</summary>
    public Task<bool> HasSucceededBoardRoleSummaryBuildAsync(Guid runId, CancellationToken cancellationToken = default)
        => _cardCategory.HasSucceededBoardRoleSummaryBuildAsync(runId, cancellationToken);

    /// <summary>Returns the latest successful rebuild record for the maintenance run, if one exists.</summary>
    public Task<BoardRoleSummaryBuildRecord?> GetSucceededBoardRoleSummaryBuildAsync(Guid runId, CancellationToken cancellationToken = default)
        => _cardCategory.GetSucceededBoardRoleSummaryBuildAsync(runId, cancellationToken);

    /// <summary>Returns the UTC end time of the latest successful rebuild, if any.</summary>
    public Task<DateTime?> GetLatestSucceededBoardRoleSummaryBuildEndUtcAsync(CancellationToken cancellationToken = default)
        => _cardCategory.GetLatestSucceededBoardRoleSummaryBuildEndUtcAsync(cancellationToken);

    /// <summary>Returns the latest non-rejected rebuild record, if any.</summary>
    public Task<BoardRoleSummaryBuildRecord?> GetLatestNonRejectedBoardRoleSummaryBuildAsync(CancellationToken cancellationToken = default)
        => _cardCategory.GetLatestNonRejectedBoardRoleSummaryBuildAsync(cancellationToken);

    /// <summary>Returns up to the requested number of build records, newest end time first.</summary>
    public Task<IReadOnlyList<BoardRoleSummaryBuildRecord>> GetRecentBoardRoleSummaryBuildsAsync(
        int limit,
        CancellationToken cancellationToken = default)
        => _cardCategory.GetRecentBoardRoleSummaryBuildsAsync(limit, cancellationToken);

    internal Task<IReadOnlyDictionary<string, int>> GetLiveCategoryDeckCountsForTestsAsync(
        string cardName, CancellationToken cancellationToken = default)
        => _cardCategory.GetLiveCategoryDeckCountsForTestsAsync(cardName, cancellationToken);

    internal Task<CardDeckTotals> GetLiveCardDeckTotalsForTestsAsync(
        string cardName, string? boardFilter = null, CancellationToken cancellationToken = default)
        => _cardCategory.GetLiveCardDeckTotalsForTestsAsync(cardName, boardFilter, cancellationToken);

    internal Task<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>> GetLivePostgresBoardRolesForTestsAsync(
        IReadOnlyCollection<string> cardNames,
        string board,
        CategoryLookupOptions? options = null,
        CancellationToken cancellationToken = default)
        => _cardCategory.GetLivePostgresBoardRolesForTestsAsync(cardNames, board, options, cancellationToken);

    internal Task<BoardRoleSummaryBuildOutcome> ResolveBoardRoleSummaryBuildForTestsAsync(BoardRoleSummaryBuildRecord failure)
        => _cardCategory.ResolveBoardRoleSummaryBuildAsync(failure);
}
