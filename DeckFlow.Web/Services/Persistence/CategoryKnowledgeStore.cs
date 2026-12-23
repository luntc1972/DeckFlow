using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using Dapper;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Reporting;
using DeckFlow.Core.Storage;
using DeckFlow.Web.Configuration;
using DeckFlow.Web.Services.Harvest;
using DeckFlow.Web.Services.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DeckFlow.Web.Services;

/// <inheritdoc/>
public sealed class CategoryKnowledgeStore : ICategoryKnowledgeStore, IBoardRoleSummaryMaintenance
{
    private const int HarvestDeckCount = 20;
    // Why: legacy skipped rows predate the skip_reason column.
    private const string UnrecordedSkipReason = "unrecorded";
    private const string ProcessedCommanderCountCacheKey = "category-knowledge:processed-commanders:count";
    private readonly string _artifactsPath;
    private readonly RelationalDatabaseConnection _connectionInfo;
    private readonly string? _databasePath;
    private readonly SemaphoreSlim _schemaGate = new(1, 1);
    private readonly SemaphoreSlim _sweepGate = new(1, 1);
    private readonly CategoryKnowledgeRepository _repository;
    private readonly ArchidektApiDeckImporter _archidektImporter;
    private readonly ArchidektRecentDecksImporter _recentDeckImporter;
    private readonly IMemoryCache _memoryCache;
    private readonly ILogger<CategoryKnowledgeStore>? _logger;
    private readonly HarvestRetentionOptions _retentionOptions;
    private readonly DeckPruningService _deckPruningService;
    private readonly StoredLiveRowsBackfillService _markerBackfillService;
    private readonly RefetchMarkService _refetchMarkService;
    private volatile bool _schemaReady;

    internal SemaphoreSlim SweepGate => _sweepGate;

    /// <summary>
    /// Initializes the knowledge store for the web app environment.
    /// </summary>
    /// <param name="environment">Web host environment for locating artifacts.</param>
    /// <param name="memoryCache">Application cache for expensive harvested-commander grid queries.</param>
    /// <param name="logger">Optional logger forwarded to the category repository and retained for store diagnostics.</param>
    /// <param name="retentionOptions">Configured post-harvest retention settings.</param>
    /// <param name="renderDiskProbe">Optional Render disk probe used for PostgreSQL retention.</param>
    public CategoryKnowledgeStore(IWebHostEnvironment environment, IMemoryCache memoryCache, ILogger<CategoryKnowledgeStore>? logger = null, IOptions<HarvestRetentionOptions>? retentionOptions = null, RenderDiskHeadroomProbe? renderDiskProbe = null)
        : this(GetContentRootPath(environment), memoryCache, logger, retentionOptions, renderDiskProbe)
    {
    }

    private static string GetContentRootPath(IWebHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        return environment.ContentRootPath;
    }

    // Why: internal so web DI continues selecting the public environment constructor.
    internal CategoryKnowledgeStore(string contentRootPath, IMemoryCache memoryCache, ILogger<CategoryKnowledgeStore>? logger = null, IOptions<HarvestRetentionOptions>? retentionOptions = null, RenderDiskHeadroomProbe? renderDiskProbe = null, RelationalDatabaseConnection? connectionInfo = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentRootPath);
        ArgumentNullException.ThrowIfNull(memoryCache);

        _connectionInfo = connectionInfo ?? DeckFlowDatabaseConnectionFactory.CreateCategoryKnowledgeConnection(contentRootPath);
        _artifactsPath = DeckFlowDatabaseConnectionFactory.ResolveArtifactsPath(contentRootPath);
        _databasePath = _connectionInfo.IsSqlite
            ? Path.Combine(_artifactsPath, "category-knowledge.db")
            : null;
        _repository = new CategoryKnowledgeRepository(_connectionInfo, logger);
        _archidektImporter = new ArchidektApiDeckImporter(logger: logger);
        _recentDeckImporter = new ArchidektRecentDecksImporter();
        _memoryCache = memoryCache;
        _logger = logger;
        _retentionOptions = retentionOptions?.Value ?? new HarvestRetentionOptions();
        // Both services share Render sample pacing through the same probe instance.
        var freeDiskProbe = CreateFreeDiskProbe(_connectionInfo, renderDiskProbe, logger);
        _deckPruningService = new DeckPruningService(_repository, _retentionOptions.ToPruningOptions(), freeDiskProbe);
        _markerBackfillService = new StoredLiveRowsBackfillService(_repository, _retentionOptions.ToPruningOptions(), freeDiskProbe);
        _refetchMarkService = new RefetchMarkService(_repository, _retentionOptions.ToPruningOptions(), freeDiskProbe);
    }

    internal static Func<CancellationToken, Task<long?>> CreateFreeDiskProbe(RelationalDatabaseConnection connectionInfo, RenderDiskHeadroomProbe? renderDiskProbe, ILogger? logger)
        => new RetryingFreeDiskProbe(SelectFreeDiskProbe(connectionInfo, renderDiskProbe, logger), logger).GetFreeBytesAsync;

    internal static Func<CancellationToken, Task<long?>> SelectFreeDiskProbe(RelationalDatabaseConnection connectionInfo, RenderDiskHeadroomProbe? renderDiskProbe, ILogger? logger)
        => connectionInfo.IsPostgres && renderDiskProbe is not null
            ? renderDiskProbe.GetFreeBytesAsync
            : new DeckPruningDiskProbe(connectionInfo, logger).GetFreeBytesAsync;

    /// <inheritdoc/>
    public async Task<DeckPruningResult?> RunPostHarvestRetentionAsync(CancellationToken cancellationToken = default)
    {
        if (_retentionOptions.PostHarvestMaxDecks == 0)
        {
            return null;
        }

        await _sweepGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureSchemaReadyAsync(cancellationToken).ConfigureAwait(false);
            return await _deckPruningService.RunRetentionAsync(_retentionOptions.PostHarvestMaxDecks, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sweepGate.Release();
        }
    }

    /// <inheritdoc/>
    public bool IsSupported => _connectionInfo.IsPostgres;

    /// <inheritdoc/>
    public Task<BoardRoleSummaryBuildHandle?> BeginAsync(CancellationToken cancellationToken)
        => _repository.BeginBoardRoleSummaryBuildAsync(cancellationToken);

    // The reserved rebuild owns its own transaction and never enters the harvest chunk loop.
    /// <inheritdoc/>
    public Task<BoardRoleSummaryBuildOutcome> RunMaintenanceAsync(
        BoardRoleSummaryBuildHandle handle, Guid runId,
        Func<BoardRoleSummaryBuildProgress, CancellationToken, Task> heartbeat, CancellationToken cancellationToken)
        => _repository.RunBoardRoleSummaryBuildAsync(handle, runId, heartbeat: heartbeat, cancellationToken: cancellationToken);

    /// <inheritdoc/>
    public Task<BoardRoleSummaryBuildOutcome> CancelAsync(BoardRoleSummaryBuildHandle handle, Guid runId)
        => _repository.CancelBoardRoleSummaryBuildAsync(handle, runId);

    /// <inheritdoc/>
    public Task RecordRejectionAsync(DbTransaction transaction, Guid runId, string reason, CancellationToken cancellationToken)
        => _repository.RecordRejectedBoardRoleSummaryBuildAsync(transaction, runId, reason, cancellationToken);

    /// <inheritdoc/>
    public Task<bool> HasSucceededAsync(Guid runId, CancellationToken cancellationToken)
        => _repository.HasSucceededBoardRoleSummaryBuildAsync(runId, cancellationToken);

    /// <inheritdoc/>
    public Task<BoardRoleSummaryBuildRecord?> GetSucceededBuildAsync(Guid runId, CancellationToken cancellationToken)
        => _repository.GetSucceededBoardRoleSummaryBuildAsync(runId, cancellationToken);

    /// <inheritdoc/>
    public Task<DateTime?> GetLatestSucceededEndUtcAsync(CancellationToken cancellationToken)
        => _repository.GetLatestSucceededBoardRoleSummaryBuildEndUtcAsync(cancellationToken);

    /// <inheritdoc/>
    public Task<BoardRoleSummaryBuildRecord?> GetLatestNonRejectedBuildAsync(CancellationToken cancellationToken)
        => _repository.GetLatestNonRejectedBoardRoleSummaryBuildAsync(cancellationToken);

    /// <inheritdoc/>
    public Task<IReadOnlyList<BoardRoleSummaryBuildRecord>> GetRecentBuildsAsync(int limit, CancellationToken cancellationToken)
        => _repository.GetRecentBoardRoleSummaryBuildsAsync(limit, cancellationToken);

    /// <inheritdoc/>
    public async Task<HarvestMaintenanceOutcome> RunMaintenanceAsync(HarvestMaintenanceOperation operation, IProgress<DeckPruningProgress>? progress = null, Func<bool>? stopBeforeBatch = null, CancellationToken cancellationToken = default)
    {
        await EnsureSchemaReadyAsync(cancellationToken).ConfigureAwait(false);
        if (operation is not HarvestMaintenanceOperation.Drain and not HarvestMaintenanceOperation.Purge and not HarvestMaintenanceOperation.Backfill and not HarvestMaintenanceOperation.Refetch and not HarvestMaintenanceOperation.BackfillSourceHarvestedUtc) throw new ArgumentOutOfRangeException(nameof(operation), operation, null);
        ILogger logger = _logger is null ? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance : _logger;
        var removed = 0;
        long afterSourceId = 0;
        var outcome = await HarvestMaintenanceChunkLoop.RunAsync(
            operation,
            _sweepGate,
            _retentionOptions.MaintenanceChunkDecks,
            async (deckCount, batchProgress, stop, token) =>
            {
                if (operation == HarvestMaintenanceOperation.Drain)
                {
                    if (_retentionOptions.MaintenanceMaxDecksPerRun > 0)
                    {
                        var remaining = _retentionOptions.MaintenanceMaxDecksPerRun - removed;
                        deckCount = Math.Min(deckCount, remaining);
                    }
                    var result = await _deckPruningService.RunRetentionAsync(deckCount, batchProgress, stop, token).ConfigureAwait(false);
                    removed += result.DecksRemoved;
                    if (_retentionOptions.MaintenanceMaxDecksPerRun > 0 && removed >= _retentionOptions.MaintenanceMaxDecksPerRun &&
                        result.StopReason is DeckPruningStopReason.MaxDecksReached or DeckPruningStopReason.Completed)
                    {
                        var excess = await _repository.CountRetentionExcessAsync(_retentionOptions.PerCommanderCap, token).ConfigureAwait(false);
                        if (excess > 0)
                        {
                            logger.LogInformation("Harvest.Maintenance.RunCapReached cap={Cap}", _retentionOptions.MaintenanceMaxDecksPerRun);
                            return result with { StopReason = DeckPruningStopReason.PerRunCapReached };
                        }
                        return result with { StopReason = DeckPruningStopReason.Completed };
                    }
                    return result;
                }
                if (operation == HarvestMaintenanceOperation.BackfillSourceHarvestedUtc)
                {
                    if (stop?.Invoke() == true)
                    {
                        token.ThrowIfCancellationRequested();
                        throw new OperationCanceledException();
                    }
                    var (lastSourceId, sourcesUpdated) = await _repository.BackfillSourceHarvestedUtcBatchAsync(
                        afterSourceId, deckCount, token).ConfigureAwait(false);
                    if (lastSourceId is null)
                    {
                        return new DeckPruningResult(0, 0, DeckPruningStopReason.Completed);
                    }
                    afterSourceId = lastSourceId.Value;
                    batchProgress.Report(new DeckPruningProgress(sourcesUpdated, 1));
                    return new DeckPruningResult(sourcesUpdated, 1, DeckPruningStopReason.MaxDecksReached);
                }
                return await (operation switch
                {
                    HarvestMaintenanceOperation.Purge => _deckPruningService.RunPurgeAsync(deckCount, batchProgress, stop, token),
                    HarvestMaintenanceOperation.Backfill => _markerBackfillService.RunAsync(deckCount, batchProgress, stop, token),
                    HarvestMaintenanceOperation.Refetch => RunRefetchChunkAsync(deckCount, batchProgress, stop, token),
                    _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, null)
                }).ConfigureAwait(false);
            },
            progress,
            logger,
            stopBeforeBatch,
            cancellationToken).ConfigureAwait(false);
        _logger?.LogInformation("Harvest.Maintenance.Completed operation={Operation} decksAffected={DecksAffected} batches={Batches} stopReason={StopReason}", outcome.Operation, outcome.DecksAffected, outcome.Batches, outcome.StopReason);
        return outcome;
    }

    private async Task<DeckPruningResult> RunRefetchChunkAsync(int deckCount, IProgress<DeckPruningProgress>? batchProgress, Func<bool>? stop, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var result = await _refetchMarkService.RunAsync(deckCount, batchProgress, stop, cancellationToken).ConfigureAwait(false);
        _logger?.LogInformation("Harvest.Maintenance.RefetchChunk decksMarked={DecksMarked} batches={Batches} elapsedMs={ElapsedMs} stopReason={StopReason}", result.DecksRemoved, result.Batches, Stopwatch.GetElapsedTime(started).TotalMilliseconds, result.StopReason);
        return result;
    }

    /// <inheritdoc/>
    public async Task<HarvestMaintenancePreview?> GetMaintenancePreviewAsync(CancellationToken cancellationToken = default)
    {
        await EnsureSchemaReadyAsync(cancellationToken).ConfigureAwait(false);
        if (!await _repository.IsStoredLiveRowsMarkerReadyAsync(cancellationToken).ConfigureAwait(false))
        {
            return new HarvestMaintenancePreview(0, 0, 0) { MarkerBackfillPending = true };
        }
        return new HarvestMaintenancePreview(
            await _repository.CountRetentionExcessAsync(_retentionOptions.PerCommanderCap, cancellationToken).ConfigureAwait(false),
            await _repository.CountPurgeCandidatesAsync(cancellationToken).ConfigureAwait(false),
            await _repository.CountRefetchCandidatesAsync(cancellationToken).ConfigureAwait(false))
        {
            QueuedForRefetch = await _repository.CountQueuedForRefetchAsync(cancellationToken).ConfigureAwait(false)
        };
    }

    /// <summary>
    /// Gets the resolved category knowledge database path, when available.
    /// </summary>
    public string? DatabasePath => _databasePath;

    /// <summary>
    /// Gets cached categories for a given card from the repository.
    /// </summary>
    /// <param name="cardName">Card name to resolve.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IReadOnlyList<string>> GetCategoriesAsync(string cardName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardName);
        await EnsureSchemaReadyAsync(cancellationToken);
        return await _repository.GetCategoriesAsync(cardName, cancellationToken);
    }

    /// <summary>
    /// Gets cached per-category deck counts for a given card from the repository.
    /// </summary>
    /// <param name="cardName">Card name to resolve.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsAsync(string cardName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardName);
        await EnsureSchemaReadyAsync(cancellationToken);
        return await _repository.GetCategoryDeckCountsAsync(cardName, cancellationToken);
    }

    /// <summary>
    /// Gets cached categories for many cards from the repository in a single query.
    /// </summary>
    /// <param name="cardNames">Card names to resolve.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(IReadOnlyCollection<string> cardNames, CancellationToken cancellationToken = default)
        => GetCategoriesForNamesAsync(cardNames, options: null, cancellationToken);

    /// <summary>Gets cached categories with caller-supplied noise-reduction limits.</summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(IReadOnlyCollection<string> cardNames, CategoryLookupOptions? options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cardNames);
        Stopwatch stopwatch = Stopwatch.StartNew();
        await EnsureSchemaReadyAsync(cancellationToken);
        _logger?.LogInformation(
            "Category lookup step {Step} took {ElapsedMs} ms for {NameCount} names",
            "EnsureSchemaReadyAsync",
            stopwatch.ElapsedMilliseconds,
            cardNames.Count);
        return await _repository.GetCategoriesForNamesAsync(
            cardNames,
            options,
            timingReporter: (step, elapsedMs, nameCount) => _logger?.LogInformation(
                "Category lookup step {Step} took {ElapsedMs} ms for {NameCount} names",
                step,
                elapsedMs,
                nameCount),
            cancellationToken: cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>> GetBoardRolesForNamesAsync(
        IReadOnlyCollection<string> cardNames,
        string board,
        CategoryLookupOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        await EnsureSchemaReadyAsync(cancellationToken);
        return await _repository.GetBoardRolesForNamesAsync(cardNames, board, options, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<UrlImportPersistResult> PersistUrlImportDeckAsync(string url, IReadOnlyList<DeckFlow.Core.Models.DeckEntry> entries, CancellationToken cancellationToken = default)
    {
        if (!ArchidektApiUrl.TryGetDeckId(url, out var deckId))
        {
            throw new ArgumentException("Invalid Archidekt deck URL.", nameof(url));
        }

        await EnsureSchemaReadyAsync(cancellationToken);
        return await _repository.PersistUrlImportDeckAsync(deckId, ArchidektApiUrl.BuildUrlSource(url), entries, cancellationToken);
    }

    /// <summary>
    /// Persists observed categories emitted during runtime lookups.
    /// </summary>
    /// <param name="source">Source label for categories.</param>
    /// <param name="cardName">Card name.</param>
    /// <param name="categories">Categories to persist.</param>
    /// <param name="quantity">Quantity recorded.</param>
    /// <param name="board">Deck board where the observation was recorded.</param>
    /// <param name="deckCountIncrement">Amount to add to processed deck counters.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task PersistObservedCategoriesAsync(string source, string cardName, IReadOnlyList<string> categories, int quantity = 1, string board = "mainboard", int deckCountIncrement = 0, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(cardName) || categories.Count == 0 || quantity <= 0)
        {
            return;
        }

        await EnsureSchemaReadyAsync(cancellationToken);
        await _repository.PersistObservedCategoriesAsync(source, cardName, categories, quantity, board, deckCountIncrement, cancellationToken);
    }

    /// <inheritdoc/>
    public Task MarkUrlDeckProcessedAsync(string deckId, string? commanderName, CancellationToken cancellationToken = default) => _repository.MarkUrlDeckProcessedAsync(deckId, commanderName, cancellationToken: cancellationToken);

    /// <inheritdoc/>
    public Task MarkUrlDeckProcessedAsync(string deckId, string? commanderName, ArchidektDeckMetadata? metadata, CancellationToken cancellationToken = default)
        => _repository.MarkUrlDeckProcessedAsync(deckId, commanderName, metadata, cancellationToken);

    /// <inheritdoc/>
    public async Task RejectUrlDeckAsync(string urlSource, string deckId, string? commanderName, ArchidektDeckMetadata? metadata, string skipReason, CancellationToken cancellationToken = default)
    {
        await _repository.RejectUrlDeckAsync(urlSource, deckId, commanderName, metadata, skipReason, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<int> GetTotalProcessedDeckCountAsync(CancellationToken cancellationToken = default)
    {
        await EnsureSchemaReadyAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return CoerceCount(await connection.ExecuteScalarAsync<object?>(new CommandDefinition(
            "SELECT COUNT(1) FROM deck_queue WHERE processed = 1 AND skipped = 0;",
            cancellationToken: cancellationToken)).ConfigureAwait(false));
    }

    internal const string ProcessedSinceSql =
        "SELECT COUNT(1) FROM deck_queue WHERE processed = 1 AND skipped = 0 AND last_checked_utc >= @cutoff;";

    /// <inheritdoc/>
    public async Task<int> GetTotalProcessedDeckCountSinceAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default)
    {
        await EnsureSchemaReadyAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        // Why: Postgres compares TEXT to TEXT so the btree on last_checked_utc is usable.
        // The cutoff matches the server's timestamptz text prefix (space separator) and relies
        // on the UTC session TimeZone. Legacy T-format rows are older than the rolling window.
        // SQLite binds DateTime through Dapper; Postgres binds the invariant UTC string.
        object parameters = _connectionInfo.IsSqlite
            ? new { cutoff = cutoffUtc }
            : new { cutoff = cutoffUtc.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) };
        return CoerceCount(await connection.ExecuteScalarAsync<object?>(new CommandDefinition(
            ProcessedSinceSql,
            parameters,
            cancellationToken: cancellationToken)).ConfigureAwait(false));
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<string, int>> GetSkipReasonCountsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureSchemaReadyAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await connection.QueryAsync<SkipReasonCountRow>(new CommandDefinition(
            "SELECT skip_reason AS Reason, COUNT(1) AS Count FROM deck_queue WHERE skipped = 1 GROUP BY skip_reason;",
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var row in rows)
        {
            counts[row.Reason ?? UnrecordedSkipReason] = CoerceCount(row.Count);
        }

        return new ReadOnlyDictionary<string, int>(counts);
    }

    /// <inheritdoc/>
    public async Task<int> GetTotalObservationCountAsync(CancellationToken cancellationToken = default)
    {
        await EnsureSchemaReadyAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        if (_connectionInfo.IsPostgres)
        {
            // Why: reltuples is a planner estimate refreshed by ANALYZE/autovacuum; the
            // schema-qualified to_regclass lookup avoids cross-schema name collisions, and
            // the <= 0 guard handles fresh deploys before planner stats exist.
            var estimate = CoerceCount(await connection.ExecuteScalarAsync<object?>(new CommandDefinition(
                "SELECT reltuples::bigint FROM pg_class WHERE oid = to_regclass(current_schema() || '.card_category_observations');",
                cancellationToken: cancellationToken)).ConfigureAwait(false));
            if (estimate > 0)
            {
                return estimate;
            }
        }

        return CoerceCount(await connection.ExecuteScalarAsync<object?>(new CommandDefinition(
            "SELECT COUNT(1) FROM card_category_observations;",
            cancellationToken: cancellationToken)).ConfigureAwait(false));
    }

    /// <inheritdoc/>
    public async Task<int> GetDistinctProcessedCommanderCountAsync(CancellationToken cancellationToken = default)
    {
        return await _memoryCache.GetOrCreateAsync(ProcessedCommanderCountCacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60);
            await EnsureSchemaReadyAsync(cancellationToken).ConfigureAwait(false);
            return await _repository.GetDistinctProcessedCommanderCountAsync(cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<HarvestedCommanderRow>> GetFilteredProcessedCommandersAsync(int page, int pageSize, CommanderGridQuery query, CancellationToken cancellationToken = default)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Max(pageSize, 1);
        var cacheKey = $"category-knowledge:filtered-commanders:rows:{page}:{pageSize}:{query.CacheToken}";
        return await _memoryCache.GetOrCreateAsync(cacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60);
            await EnsureSchemaReadyAsync(cancellationToken).ConfigureAwait(false);
            var rows = await _repository.GetFilteredProcessedCommanderRowsAsync(page, pageSize, query, cancellationToken).ConfigureAwait(false);
            return (IReadOnlyList<HarvestedCommanderRow>)rows.Select(row => new HarvestedCommanderRow(row.CommanderName, row.DeckCount, row.LastProcessedUtc)).ToList();
        }).ConfigureAwait(false) ?? Array.Empty<HarvestedCommanderRow>();
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<HarvestedCommanderRow>> GetAllFilteredProcessedCommandersAsync(CommanderGridQuery query, int maxRows, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxRows, 1);
        await EnsureSchemaReadyAsync(cancellationToken).ConfigureAwait(false);
        // Why: an export must observe newly categorized decks instead of a stale grid result.
        var rows = await _repository.GetFilteredProcessedCommanderRowsAsync(1, maxRows, query, cancellationToken).ConfigureAwait(false);
        return rows.Select(row => new HarvestedCommanderRow(row.CommanderName, row.DeckCount, row.LastProcessedUtc)).ToList();
    }

    /// <inheritdoc/>
    public async Task<int> GetFilteredProcessedCommanderCountAsync(CommanderGridQuery query, CancellationToken cancellationToken = default)
    {
        var cacheKey = $"category-knowledge:filtered-commanders:count:{query.CacheToken}";
        return await _memoryCache.GetOrCreateAsync(cacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60);
            await EnsureSchemaReadyAsync(cancellationToken).ConfigureAwait(false);
            return await _repository.GetFilteredProcessedCommanderCountAsync(query, cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<int> GetUnprocessedCountAsync(CancellationToken cancellationToken = default)
    {
        await EnsureSchemaReadyAsync(cancellationToken).ConfigureAwait(false);
        return await _repository.GetUnprocessedCountAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<long?> GetDatabaseSizeBytesAsync(CancellationToken cancellationToken = default)
    {
        if (!_connectionInfo.IsPostgres)
        {
            try
            {
                var databasePath = _connectionInfo.ExtractSqlitePath();
                var databaseFile = new FileInfo(databasePath);
                return databaseFile.Exists ? databaseFile.Length : null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                _logger?.LogDebug(exception, "Unable to determine SQLite database size.");
                return null;
            }
        }

        await EnsureSchemaReadyAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var result = await connection.ExecuteScalarAsync<object?>(new CommandDefinition(
            "SELECT pg_database_size(current_database())",
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return result is long bytes ? bytes : null;
    }

    /// <summary>
    /// Runs an extended cache sweep for the specified duration.
    /// </summary>
    /// <param name="logger">Logger for the sweep.</param>
    /// <param name="durationSeconds">Duration in seconds.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="progress">Optional progress reporter for processed deck counts.</param>
    public async Task<ArchidektCacheRunResult> RunCacheSweepAsync(ILogger logger, int durationSeconds, CancellationToken cancellationToken = default, IProgress<int>? progress = null)
    {
        await EnsureSchemaReadyAsync(cancellationToken);
        await _sweepGate.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(_artifactsPath);
            var session = new ArchidektDeckCacheSession(_repository, _archidektImporter, _recentDeckImporter, logger);
            var result = await session.RunAsync(
                TimeSpan.FromSeconds(durationSeconds),
                queueBatchSize: 5,
                fetchBatchSize: HarvestDeckCount,
                cancellationToken: cancellationToken,
                progress: progress);
            logger.LogInformation(
                "Archidekt cache sweep completed with {DecksAdded} added, {DecksUpdated} updated, {DecksUnchanged} unchanged, and {DecksSkipped} skipped decks.",
                result.DecksAdded,
                result.DecksUpdated,
                result.DecksUnchanged,
                result.DecksSkipped);
            return result;
        }
        finally
        {
            _sweepGate.Release();
        }
    }

    /// <summary>
    /// Runs a bounded Archidekt update sweep and persists observed categories.
    /// </summary>
    /// <param name="logger">Logger for the sweep.</param>
    /// <param name="durationSeconds">Duration in seconds.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="progress">Optional progress reporter for processed deck counts.</param>
    public async Task<ArchidektUpdateRunResult> RunUpdateSweepAsync(ILogger logger, int durationSeconds, CancellationToken cancellationToken = default, IProgress<int>? progress = null)
    {
        await EnsureSchemaReadyAsync(cancellationToken);
        // Bulk and update sweeps share deck_queue and the limiter, so one gate serializes them in-process.
        await _sweepGate.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(_artifactsPath);
            var session = new ArchidektDeckCacheSession(_repository, _archidektImporter, _recentDeckImporter, logger);
            var result = await session.RunUpdateAsync(
                TimeSpan.FromSeconds(durationSeconds),
                fetchBatchSize: HarvestDeckCount,
                cancellationToken: cancellationToken,
                progress: progress);
            logger.LogInformation(
                "Archidekt update sweep completed with {PagesPolled} pages polled, {RefreshesRequeued} refreshes requeued, {RefreshesDrained} refreshes drained, {NewIdsSeen} new ids left for bulk, and {DecksSkipped} skipped decks.",
                result.PagesPolled,
                result.RefreshesRequeued,
                result.RefreshesDrained,
                result.NewIdsSeen,
                result.DecksSkipped);
            return result;
        }
        finally
        {
            _sweepGate.Release();
        }
    }

    /// <summary>
    /// Retrieves cached category rows for a card.
    /// </summary>
    /// <param name="cardName">Card name to query.</param>
    /// <param name="boardFilter">Optional board name used to filter observations.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardName);
        await EnsureSchemaReadyAsync(cancellationToken);
        return await _repository.GetCategoryRowsForCardAsync(cardName, boardFilter, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commanderName);
        await EnsureSchemaReadyAsync(cancellationToken);
        return await _repository.GetCategoryRowsForCommanderAsync(commanderName, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, int maxRows, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commanderName);
        await EnsureSchemaReadyAsync(cancellationToken);
        return await _repository.GetCategoryRowsForCommanderAsync(commanderName, maxRows, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsForCommanderAsync(string commanderName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commanderName);
        await EnsureSchemaReadyAsync(cancellationToken);
        return await _repository.GetCategoryDeckCountsForCommanderAsync(commanderName, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<CommanderCategoryKnowledge> GetCommanderCategoryKnowledgeAsync(string commanderName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commanderName);
        await EnsureSchemaReadyAsync(cancellationToken);
        return await _repository.GetCommanderCategoryKnowledgeAsync(commanderName, cancellationToken);
    }

    /// <summary>
    /// Retrieves overall deck totals for the provided card.
    /// </summary>
    public async Task<CardDeckTotals> GetCardDeckTotalsAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardName);
        await EnsureSchemaReadyAsync(cancellationToken);
        return await _repository.GetCardDeckTotalsAsync(cardName, boardFilter, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<int> GetCommanderDeckCountAsync(string commanderName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commanderName);
        await EnsureSchemaReadyAsync(cancellationToken);
        return await _repository.GetCommanderDeckCountAsync(commanderName, cancellationToken);
    }

    /// <summary>
    /// Gets the number of decks whose categories have been cached.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<int> GetProcessedDeckCountAsync(CancellationToken cancellationToken = default)
    {
        if (!_schemaReady)
        {
            return GetProcessedDeckCountCoreAsync(cancellationToken);
        }

        return _repository.GetProcessedDeckCountAsync(cancellationToken);
    }

    private async Task<int> GetProcessedDeckCountCoreAsync(CancellationToken cancellationToken)
    {
        await EnsureSchemaReadyAsync(cancellationToken);
        return await _repository.GetProcessedDeckCountAsync(cancellationToken);
    }

    private async Task EnsureSchemaReadyAsync(CancellationToken cancellationToken)
    {
        if (_schemaReady)
        {
            return;
        }

        await _schemaGate.WaitAsync(cancellationToken);
        try
        {
            if (_schemaReady)
            {
                return;
            }

            if (_connectionInfo.IsSqlite)
            {
                Directory.CreateDirectory(_artifactsPath);
            }
            await _repository.EnsureSchemaAsync(cancellationToken);
            _schemaReady = true;
        }
        finally
        {
            _schemaGate.Release();
        }
    }

    private async Task<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = _connectionInfo.CreateConnection();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }

    internal static int CoerceCount(object? result)
    {
        return result switch
        {
            null => 0,
            DBNull => 0,
            long value => ClampCount(value),
            int value => Math.Max(value, 0),
            _ => ClampCount(Convert.ToInt64(result, CultureInfo.InvariantCulture))
        };
    }

    private sealed class SkipReasonCountRow
    {
        public string? Reason { get; init; }

        public object? Count { get; init; }
    }

    private static int ClampCount(long value)
        => value <= 0 ? 0 : value > int.MaxValue ? int.MaxValue : (int)value;
}
