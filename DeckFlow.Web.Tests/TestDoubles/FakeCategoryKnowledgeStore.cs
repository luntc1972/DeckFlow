using DeckFlow.Core.Reporting;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using System.Data.Common;
using DeckFlow.Web.Services;
using DeckFlow.Web.Services.Harvest;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Stateful fake <see cref="ICategoryKnowledgeStore"/> that returns configurable processed-deck counts
/// and captures submitted knowledge rows for assertion in tests.
/// </summary>
public sealed class FakeCategoryKnowledgeStore : ICategoryKnowledgeStore, IBoardRoleSummaryMaintenance
{
    /// <inheritdoc/>
    public bool IsSupported { get; init; }

    public IReadOnlyList<BoardRoleSummaryBuildRecord>? RecentBuilds { get; init; }

    public DateTime? LatestSucceededEndUtc { get; init; }

    /// <summary>Gets the number of rebuild history queries attempted.</summary>
    public int RebuildHistoryCalls { get; private set; }
    public int LatestNonRejectedBuildCalls { get; private set; }

    public Task<BoardRoleSummaryBuildHandle?> BeginAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<BoardRoleSummaryBuildOutcome> RunMaintenanceAsync(BoardRoleSummaryBuildHandle handle, Guid runId,
        Func<BoardRoleSummaryBuildProgress, CancellationToken, Task> heartbeat, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<BoardRoleSummaryBuildOutcome> CancelAsync(BoardRoleSummaryBuildHandle handle, Guid runId) => throw new NotSupportedException();
    public Task RecordRejectionAsync(DbTransaction transaction, Guid runId, string reason, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<bool> HasSucceededAsync(Guid runId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<BoardRoleSummaryBuildRecord?> GetSucceededBuildAsync(Guid runId, CancellationToken cancellationToken)
    {
        RebuildHistoryCalls++;
        throw new NotSupportedException();
    }

    public Task<DateTime?> GetLatestSucceededEndUtcAsync(CancellationToken cancellationToken)
        => IsSupported ? Task.FromResult(LatestSucceededEndUtc) : throw new NotSupportedException();

    public Task<BoardRoleSummaryBuildRecord?> GetLatestNonRejectedBuildAsync(CancellationToken cancellationToken)
    {
        LatestNonRejectedBuildCalls++;
        if (!IsSupported || RecentBuilds is null) throw new NotSupportedException();

        return Task.FromResult(RecentBuilds.FirstOrDefault(build => build.Status != BoardRoleSummaryBuildStatus.Rejected));
    }

    public Task<IReadOnlyList<BoardRoleSummaryBuildRecord>> GetRecentBuildsAsync(int limit, CancellationToken cancellationToken)
    {
        RebuildHistoryCalls++;
        if (!IsSupported || RecentBuilds is null) throw new NotSupportedException();

        return Task.FromResult<IReadOnlyList<BoardRoleSummaryBuildRecord>>(RecentBuilds.Take(limit).ToArray());
    }

    private readonly Queue<int> _processedDeckCounts = new();
    private int _lastProcessedDeckCount;

    public FakeCategoryKnowledgeStore(int initialProcessedDeckCount = 0, int finalProcessedDeckCount = 0)
    {
        SetProcessedDeckCounts(initialProcessedDeckCount, finalProcessedDeckCount);
    }

    public int GetProcessedDeckCountCalls { get; private set; }

    public int GetCommanderDeckCountCalls { get; private set; }

    public int GetCategoryDeckCountsForCommanderCalls { get; private set; }

    public int GetCommanderCategoryKnowledgeCalls { get; private set; }

    public HarvestMaintenancePreview? MaintenancePreview { get; set; }

    public bool MaintenancePreviewBlocksUntilCancelled { get; set; }

    public int MaintenancePreviewCalls { get; private set; }

    public Exception? MaintenancePreviewException { get; set; }

    public int RunCacheSweepCalls { get; private set; }

    public ArchidektCacheRunResult RunCacheSweepResult { get; set; } = new(0, 0, 0, 0, 0, TimeSpan.Zero);

    public Exception? RunCacheSweepException { get; set; }

    public int RunPostHarvestRetentionCalls { get; private set; }

    public Exception? RunPostHarvestRetentionException { get; set; }

    public DeckPruningResult? RunPostHarvestRetentionResult { get; set; }

    public TaskCompletionSource? RunPostHarvestRetentionGate { get; set; }

    public CancellationToken RunPostHarvestRetentionToken { get; private set; }

    /// <summary>Number of update sweeps requested.</summary>
    public int RunUpdateSweepCalls { get; private set; }

    /// <summary>Configurable result returned by update sweeps.</summary>
    public ArchidektUpdateRunResult RunUpdateSweepResult { get; set; } = new(0, 0, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Optional exception thrown by update sweeps.</summary>
    public Exception? RunUpdateSweepException { get; set; }

    /// <summary>When true, update sweeps wait until cancelled.</summary>
    public bool RunUpdateSweepBlocksUntilCancelled { get; set; }

    public int RunMaintenanceCalls { get; private set; }

    public HarvestMaintenanceOperation? LastMaintenanceOperation { get; private set; }

    public HarvestMaintenanceOutcome RunMaintenanceOutcome { get; set; } = new(HarvestMaintenanceOperation.Drain, 0, 0, DeckPruningStopReason.Completed);

    public Exception? RunMaintenanceException { get; set; }

    public Func<HarvestMaintenanceOperation, IProgress<DeckPruningProgress>?, Func<bool>?, CancellationToken, Task<HarvestMaintenanceOutcome>>? RunMaintenanceHandler { get; set; }

    public int? RunMaintenanceProgress { get; set; }

    public bool RunMaintenanceBlocksUntilCancelled { get; set; }

    /// <summary>Duration passed to the latest update sweep.</summary>
    public int? LastRunUpdateSweepDurationSeconds { get; private set; }

    public int TotalProcessedDeckCount { get; set; }

    public string? LastUrlDeckId { get; private set; }

    public string? LastUrlCommanderName { get; private set; }

    public ArchidektDeckMetadata? LastUrlMetadata { get; private set; }

    public int PersistObservedCategoriesCalls { get; private set; }

    public List<(string Source, string DeckId, string? CommanderName, ArchidektDeckMetadata? Metadata, string SkipReason)> RejectedUrlDecks { get; } = new();

    public int DistinctProcessedCommanderCount { get; set; }

    public int GetDistinctProcessedCommanderCountCalls { get; private set; }

    public int UnprocessedCount { get; set; }

    public int GetUnprocessedCountCalls { get; private set; }

    public IReadOnlyList<CategoryKnowledgeRow> CategoryRowsResult { get; set; } = Array.Empty<CategoryKnowledgeRow>();

    public List<CategoryDeckMembership> Memberships { get; } = new();

    public int CommanderDeckCount { get; set; }

    public IReadOnlyList<HarvestedCommanderRow> PagedCommandersResult { get; set; } = Array.Empty<HarvestedCommanderRow>();

    public IReadOnlyList<HarvestedCommanderRow> AllFilteredCommandersResult { get; set; } = Array.Empty<HarvestedCommanderRow>();

    public int GetAllFilteredProcessedCommandersCalls { get; private set; }

    public int LastExportMaxRows { get; private set; }

    public int LastPagedCommanderPage { get; private set; }

    public int LastPagedCommanderPageSize { get; private set; }

    public CommanderGridQuery? LastCommanderGridQuery { get; private set; }

    public int? FilteredCommanderCount { get; set; }

    public void SetProcessedDeckCounts(params int[] counts)
    {
        _processedDeckCounts.Clear();

        foreach (var count in counts)
        {
            _processedDeckCounts.Enqueue(count);
        }

        _lastProcessedDeckCount = counts.Length > 0 ? counts[^1] : 0;
    }

    public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<CategoryKnowledgeRow>>(Array.Empty<CategoryKnowledgeRow>());

    public Task<int> GetProcessedDeckCountAsync(CancellationToken cancellationToken = default)
    {
        GetProcessedDeckCountCalls++;

        if (_processedDeckCounts.Count > 0)
        {
            _lastProcessedDeckCount = _processedDeckCounts.Dequeue();
        }

        return Task.FromResult(_lastProcessedDeckCount);
    }

    public Task<ArchidektCacheRunResult> RunCacheSweepAsync(ILogger logger, int durationSeconds, CancellationToken cancellationToken = default, IProgress<int>? progress = null)
    {
        RunCacheSweepCalls++;

        if (RunCacheSweepException is not null)
        {
            throw RunCacheSweepException;
        }

        return Task.FromResult(RunCacheSweepResult);
    }

    public async Task<DeckPruningResult?> RunPostHarvestRetentionAsync(CancellationToken cancellationToken = default)
    {
        RunPostHarvestRetentionCalls++;
        RunPostHarvestRetentionToken = cancellationToken;

        if (RunPostHarvestRetentionGate is not null)
        {
            await RunPostHarvestRetentionGate.Task.ConfigureAwait(false);
        }

        if (RunPostHarvestRetentionException is not null)
        {
            throw RunPostHarvestRetentionException;
        }

        return RunPostHarvestRetentionResult;
    }

    public async Task<ArchidektUpdateRunResult> RunUpdateSweepAsync(ILogger logger, int durationSeconds, CancellationToken cancellationToken = default, IProgress<int>? progress = null)
    {
        RunUpdateSweepCalls++;
        LastRunUpdateSweepDurationSeconds = durationSeconds;

        if (RunUpdateSweepBlocksUntilCancelled)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        if (RunUpdateSweepException is not null)
        {
            throw RunUpdateSweepException;
        }

        return RunUpdateSweepResult;
    }

    public async Task<HarvestMaintenanceOutcome> RunMaintenanceAsync(HarvestMaintenanceOperation operation, IProgress<DeckPruningProgress>? progress = null, Func<bool>? stopBeforeBatch = null, CancellationToken cancellationToken = default)
    {
        RunMaintenanceCalls++;
        LastMaintenanceOperation = operation;
        if (RunMaintenanceHandler is not null) return await RunMaintenanceHandler(operation, progress, stopBeforeBatch, cancellationToken);
        if (RunMaintenanceProgress is not null) progress?.Report(new(RunMaintenanceProgress.Value, 1));
        if (RunMaintenanceBlocksUntilCancelled) await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        if (RunMaintenanceException is not null) throw RunMaintenanceException;
        return RunMaintenanceOutcome;
    }

    /// <summary>Configurable per-card categories; empty by default so unset cards resolve to no roles.</summary>
    public Dictionary<string, IReadOnlyList<string>> CategoriesByName { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Configurable per-card weighted deck counts keyed by canonical category label.</summary>
    public Dictionary<string, IReadOnlyDictionary<string, int>> CategoryDeckCountsByName { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Number of times the batch lookup ran — a plan-presence analysis must call it exactly once.</summary>
    public int GetCategoriesForNamesCalls { get; private set; }

    /// <summary>Configurable roles returned by the board-role lookup.</summary>
    public Dictionary<string, IReadOnlyList<BoardCategoryRole>> BoardRolesByName { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Records each board-role batch and its board.</summary>
    public List<(string Board, IReadOnlyList<string> Names)> BoardRoleLookups { get; } = [];

    public Task<IReadOnlyList<string>> GetCategoriesAsync(string cardName, CancellationToken cancellationToken = default)
        => Task.FromResult(CategoriesByName.TryGetValue(cardName, out var categories)
            ? categories
            : (IReadOnlyList<string>)Array.Empty<string>());

    public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsAsync(string cardName, CancellationToken cancellationToken = default)
        => Task.FromResult(CategoryDeckCountsByName.TryGetValue(cardName, out var categoryDeckCounts)
            ? categoryDeckCounts
            : (IReadOnlyDictionary<string, int>)new Dictionary<string, int>(StringComparer.Ordinal));

    public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(IReadOnlyCollection<string> cardNames, CategoryLookupOptions options, CancellationToken cancellationToken = default)
        => GetCategoriesForNamesAsync(cardNames, cancellationToken);

    public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(IReadOnlyCollection<string> cardNames, CancellationToken cancellationToken = default)
    {
        GetCategoriesForNamesCalls++;
        var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in cardNames)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            result[name] = CategoriesByName.TryGetValue(name, out var categories) ? categories : Array.Empty<string>();
        }

        return Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>(result);
    }

    public bool UrlImportArchived { get; set; }

    public List<(string Url, IReadOnlyList<DeckFlow.Core.Models.DeckEntry> Entries)> UrlImportCalls { get; } = new();

    public Task<UrlImportPersistResult> PersistUrlImportDeckAsync(string url, IReadOnlyList<DeckFlow.Core.Models.DeckEntry> entries, CancellationToken cancellationToken = default)
    {
        UrlImportCalls.Add((url, entries));
        return Task.FromResult(new UrlImportPersistResult(UrlImportArchived));
    }

    public Task PersistObservedCategoriesAsync(string source, string cardName, IReadOnlyList<string> categories, int quantity = 1, string board = "mainboard", int deckCountIncrement = 0, CancellationToken cancellationToken = default)
    {
        PersistObservedCategoriesCalls++;
        return Task.CompletedTask;
    }

    public Task RejectUrlDeckAsync(string urlSource, string deckId, string? commanderName, ArchidektDeckMetadata? metadata, string skipReason, CancellationToken cancellationToken = default)
    {
        RejectedUrlDecks.Add((urlSource, deckId, commanderName, metadata, skipReason));
        return Task.CompletedTask;
    }

    public Task MarkUrlDeckProcessedAsync(string deckId, string? commanderName, CancellationToken cancellationToken = default)
    {
        LastUrlDeckId = deckId;
        LastUrlCommanderName = commanderName;
        return Task.CompletedTask;
    }

    public Task MarkUrlDeckProcessedAsync(string deckId, string? commanderName, ArchidektDeckMetadata? metadata, CancellationToken cancellationToken = default)
    {
        LastUrlDeckId = deckId;
        LastUrlCommanderName = commanderName;
        LastUrlMetadata = metadata;
        return Task.CompletedTask;
    }

    public Task<int> GetTotalProcessedDeckCountAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(TotalProcessedDeckCount);

    public Task<int> GetTotalProcessedDeckCountSinceAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default)
        => Task.FromResult(0);

    public Task<int> GetTotalObservationCountAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(0);

    public Task<int> GetUnprocessedCountAsync(CancellationToken cancellationToken = default)
    {
        GetUnprocessedCountCalls++;
        return Task.FromResult(UnprocessedCount);
    }

    public Task<IReadOnlyList<HarvestedCommanderRow>> GetFilteredProcessedCommandersAsync(int page, int pageSize, CommanderGridQuery query, CancellationToken cancellationToken = default)
    {
        LastPagedCommanderPage = page;
        LastPagedCommanderPageSize = pageSize;
        LastCommanderGridQuery = query;
        return Task.FromResult(PagedCommandersResult);
    }

    public Task<IReadOnlyList<HarvestedCommanderRow>> GetAllFilteredProcessedCommandersAsync(CommanderGridQuery query, int maxRows, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxRows, 1);
        LastCommanderGridQuery = query;
        GetAllFilteredProcessedCommandersCalls++;
        LastExportMaxRows = maxRows;
        return Task.FromResult<IReadOnlyList<HarvestedCommanderRow>>(AllFilteredCommandersResult.Take(maxRows).ToList());
    }

    public Task<int> GetDistinctProcessedCommanderCountAsync(CancellationToken cancellationToken = default)
    {
        GetDistinctProcessedCommanderCountCalls++;
        return Task.FromResult(DistinctProcessedCommanderCount);
    }

    public Task<int> GetFilteredProcessedCommanderCountAsync(CommanderGridQuery query, CancellationToken cancellationToken = default)
    {
        LastCommanderGridQuery = query;
        return Task.FromResult(FilteredCommanderCount ?? DistinctProcessedCommanderCount);
    }

    public Task<long?> GetDatabaseSizeBytesAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<long?>(null);

    /// <inheritdoc/>
    public Task<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>> GetBoardRolesForNamesAsync(
        IReadOnlyCollection<string> cardNames, string board, CategoryLookupOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        BoardRoleLookups.Add((board, cardNames.ToArray()));
        var roles = cardNames.ToDictionary(name => name, name => BoardRolesByName.GetValueOrDefault(name) ?? [],
            StringComparer.OrdinalIgnoreCase);
        return Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>>(roles);
    }

    public Task<CardDeckTotals> GetCardDeckTotalsAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default)
        => Task.FromResult(CardDeckTotals.Empty);

    public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, CancellationToken cancellationToken = default)
        => Task.FromResult(CategoryRowsResult);

    public async Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, int maxRows, CancellationToken cancellationToken = default)
    {
        var rows = await GetCategoryRowsForCommanderAsync(commanderName, cancellationToken);
        return rows.Count <= (long)maxRows + 1 ? rows : rows.Take(maxRows + 1).ToArray();
    }

    public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsForCommanderAsync(string commanderName, CancellationToken cancellationToken = default)
    {
        GetCategoryDeckCountsForCommanderCalls++;
        return Task.FromResult(CountMembershipDecks());
    }

    public Task<CommanderCategoryKnowledge> GetCommanderCategoryKnowledgeAsync(string commanderName, CancellationToken cancellationToken = default)
    {
        GetCommanderCategoryKnowledgeCalls++;
        return Task.FromResult(new CommanderCategoryKnowledge(CategoryRowsResult, CountMembershipDecks()));
    }

    private IReadOnlyDictionary<string, int> CountMembershipDecks()
        => Memberships
            .Where(m => !string.IsNullOrWhiteSpace(m.Category))
            .GroupBy(m => CategoryCanonicalizer.CanonicalKey(m.Category), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(m => m.DeckId).Distinct().Count(), StringComparer.Ordinal);

    public Task<int> GetCommanderDeckCountAsync(string commanderName, CancellationToken cancellationToken = default)
    {
        GetCommanderDeckCountCalls++;
        return Task.FromResult(CommanderDeckCount);
    }

    public async Task<HarvestMaintenancePreview?> GetMaintenancePreviewAsync(CancellationToken cancellationToken = default)
    {
        MaintenancePreviewCalls++;
        if (MaintenancePreviewException is not null) throw MaintenancePreviewException;
        if (MaintenancePreviewBlocksUntilCancelled) await Task.Delay(Timeout.Infinite, cancellationToken);
        return MaintenancePreview;
    }
}
