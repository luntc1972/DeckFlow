using DeckFlow.Core.Models;
using Microsoft.Extensions.Logging;
using DeckFlow.Core.Reporting;
using DeckFlow.Core.Storage;
using DeckFlow.Core.Integration;

namespace DeckFlow.Core.Knowledge;

/// <summary>
/// Reads and writes card-category knowledge rows in the SQLite or Postgres knowledge-cache database.
/// </summary>
public sealed partial class CategoryKnowledgeRepository
{
    private readonly RelationalDatabaseConnection _connectionInfo;
    private readonly ILogger? _logger;
    private readonly string? _databasePath;
    private readonly string _directoryPath;
    private readonly CategoryCacheSchema _schema;
    private readonly DeckQueueRepository _deckQueue;
    private readonly CardCategoryRepository _cardCategory;

    internal Task RemoveArchivedDecksAsync(IReadOnlyList<(long DeckQueueId, string SkipReason)> decks, CancellationToken cancellationToken = default)
        => _cardCategory.RemoveArchivedDecksAsync(decks, cancellationToken);

    /// <summary>
    /// Initializes the repository for the provided SQLite database path.
    /// </summary>
    public CategoryKnowledgeRepository(string databasePath, ILogger? logger = null)
        : this(RelationalDatabaseConnection.FromSqlitePath(databasePath), logger)
    {
    }

    /// <summary>
    /// Initializes the repository for the provided relational connection information.
    /// </summary>
    /// <param name="connectionInfo">Provider and connection string details for the knowledge database.</param>
    /// <param name="logger">Optional logger for schema and index warnings.</param>
    public CategoryKnowledgeRepository(RelationalDatabaseConnection connectionInfo, ILogger? logger = null)
    {
        _connectionInfo = connectionInfo;
        _logger = logger;
        _databasePath = connectionInfo.IsSqlite
            ? connectionInfo.ExtractSqlitePath()
            : null;
        _directoryPath = _databasePath is null
            ? string.Empty
            : Path.GetDirectoryName(_databasePath) ?? Directory.GetCurrentDirectory();
        _schema = new CategoryCacheSchema(connectionInfo, _directoryPath, logger);
        _deckQueue = new DeckQueueRepository(connectionInfo, _schema);
        _cardCategory = new CardCategoryRepository(connectionInfo, _schema);
    }

    /// <summary>
    /// Gets the SQLite database path when the repository is configured for SQLite storage.
    /// </summary>
    public string? DatabasePath => _databasePath;

    /// <summary>Reads whether the stored-live-row marker backfill has completed.</summary>
    public Task<bool> IsStoredLiveRowsMarkerReadyAsync(CancellationToken cancellationToken = default)
        => _deckQueue.IsStoredLiveRowsMarkerReadyAsync(cancellationToken);

    internal Task<StoredLiveRowsBackfillBatch> RunStoredLiveRowsBackfillBatchAsync(int maxDecks, CancellationToken cancellationToken = default)
        => _deckQueue.RunStoredLiveRowsBackfillBatchAsync(maxDecks, cancellationToken);

    internal Task<RefetchMarkBatch> RunRefetchMarkBatchAsync(int maxDecks, CancellationToken cancellationToken = default)
        => _deckQueue.RunRefetchMarkBatchAsync(maxDecks, cancellationToken);

    /// <summary>
    /// Ensures the database schema and required tables exist.
    /// </summary>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    public Task EnsureSchemaAsync(CancellationToken cancellationToken = default)
        => _schema.EnsureSchemaAsync(cancellationToken, ensureRetentionFingerprint: true);

    /// <summary>
    /// Backfills the qualified category side table outside read-request execution.
    /// </summary>
    public Task EnsureCardCategoryQualifiedBackfilledAsync(CancellationToken cancellationToken = default)
        => _schema.EnsureCardCategoryQualifiedBackfilledAsync(cancellationToken);

    /// <summary>
    /// Retrieves previously observed categories for the specified card.
    /// </summary>
    /// <param name="cardName">Card name to look up.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    public Task<IReadOnlyList<string>> GetCategoriesAsync(string cardName, CancellationToken cancellationToken = default)
        => _cardCategory.GetCategoriesAsync(cardName, cancellationToken);

    /// <summary>
    /// Retrieves per-category deck counts for the specified card, keyed by canonical category label.
    /// PostgreSQL uses counts from the last completed board-role rebuild when available and falls back to live counts otherwise.
    /// </summary>
    /// <param name="cardName">Card name to look up.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsAsync(string cardName, CancellationToken cancellationToken = default)
        => _cardCategory.GetCategoryDeckCountsAsync(cardName, cancellationToken);

    /// <summary>
    /// Batch equivalent of <see cref="GetCategoriesAsync"/>: resolves categories for many cards in a
    /// single query. Returns a dictionary keyed by the original requested name (case-insensitive).
    /// </summary>
    /// <param name="cardNames">Card names to resolve.</param>
    /// <param name="timingReporter">Optional callback for reporting lookup step timings.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(
        IReadOnlyCollection<string> cardNames,
        Action<string, long, int>? timingReporter = null,
        CancellationToken cancellationToken = default)
        => _cardCategory.GetCategoriesForNamesAsync(
            cardNames,
            timingReporter: timingReporter,
            cancellationToken: cancellationToken);

    /// <summary>Gets categories with caller-supplied noise-reduction limits.</summary>
    public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(
        IReadOnlyCollection<string> cardNames,
        CategoryLookupOptions? options,
        Action<string, long, int>? timingReporter = null,
        CancellationToken cancellationToken = default)
        => _cardCategory.GetCategoriesForNamesAsync(cardNames, options, timingReporter, cancellationToken);

    /// <summary>Gets qualifying canonical roles for each requested card on the specified board.</summary>
    /// <param name="cardNames">Card names to resolve.</param>
    /// <param name="board">Board whose deck appearances are counted.</param>
    /// <param name="options">Optional board-role thresholds.</param>
    /// <param name="cancellationToken">Token used to cancel the query.</param>
    /// <returns>Roles by requested name, using case-insensitive keys and empty lists for cards without qualifying roles.</returns>
    public Task<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>> GetBoardRolesForNamesAsync(
        IReadOnlyCollection<string> cardNames,
        string board,
        CategoryLookupOptions? options = null,
        CancellationToken cancellationToken = default)
        => _cardCategory.GetBoardRolesForNamesAsync(cardNames, board, options, cancellationToken);

    /// <summary>
    /// Retrieves detail rows for a card, including display name and count.
    /// </summary>
    /// <param name="cardName">Card name to query.</param>
    /// <param name="boardFilter">Optional board name to filter the category rows.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCardAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default)
        => _cardCategory.GetCategoryRowsForCardAsync(cardName, boardFilter, cancellationToken);

    /// <summary>
    /// Returns all card-category observations from decks led by <paramref name="commanderName"/>,
    /// aggregated across every harvested deck that has this commander in the commander zone.
    /// </summary>
    public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, CancellationToken cancellationToken = default)
        => _cardCategory.GetCategoryRowsForCommanderAsync(commanderName, cancellationToken);

    /// <summary>Returns up to one more than the requested number of filtered commander rows.</summary>
    public Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, int maxRows, CancellationToken cancellationToken = default)
        => _cardCategory.GetCategoryRowsForCommanderAsync(commanderName, maxRows, cancellationToken);

    /// <summary>Returns distinct deck counts grouped by canonical category for the commander.</summary>
    public Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsForCommanderAsync(string commanderName, CancellationToken cancellationToken = default)
        => _cardCategory.GetCategoryDeckCountsForCommanderAsync(commanderName, cancellationToken);

    /// <summary>Returns filtered commander rows and the deck counts derived from them in one row load.</summary>
    public Task<CommanderCategoryKnowledge> GetCommanderCategoryKnowledgeAsync(string commanderName, CancellationToken cancellationToken = default)
        => _cardCategory.GetCommanderCategoryKnowledgeAsync(commanderName, cancellationToken);

    /// <summary>
    /// Returns the processed-deck-only global baseline used for category lift calculations.
    /// </summary>
    public Task<GlobalCategoryBaseline> GetGlobalCategoryBaselineAsync(CancellationToken cancellationToken = default)
        => _cardCategory.GetGlobalCategoryBaselineAsync(cancellationToken);

    /// <summary>
    /// Returns category and pair counts for processed decks present on the selected boards, including untagged decks.
    /// </summary>
    public Task<GlobalCategoryBaseline> GetBoardAwareGlobalCategoryBaselineAsync(
        IReadOnlyCollection<string> boards,
        CancellationToken cancellationToken = default)
        => _cardCategory.GetBoardAwareGlobalCategoryBaselineAsync(boards, cancellationToken);

    /// <summary>
    /// Returns per-deck card-category memberships from decks led by <paramref name="commanderName"/>.
    /// </summary>
    /// <param name="commanderName">Commander name to query.</param>
    /// <param name="boardFilter">Optional <c>mainboard</c>/<c>sideboard</c> filter; defaults to unfiltered.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    public Task<IReadOnlyList<CategoryDeckMembership>> GetCategoryDeckMembershipForCommanderAsync(
        string commanderName,
        string? boardFilter = null,
        CancellationToken cancellationToken = default)
        => _cardCategory.GetCategoryDeckMembershipForCommanderAsync(commanderName, boardFilter, cancellationToken);

    /// <summary>
    /// Returns distinct per-deck cards from decks led by <paramref name="commanderName"/>.
    /// </summary>
    /// <param name="commanderName">Commander name to query.</param>
    /// <param name="boards">Boards to include, or null to include all boards.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    public Task<IReadOnlyList<CommanderDeckCard>> GetDeckCardsForCommanderAsync(
        string commanderName,
        IReadOnlyCollection<string>? boards = null,
        CancellationToken cancellationToken = default)
        => _cardCategory.GetDeckCardsForCommanderAsync(commanderName, boards, cancellationToken);

    /// <summary>
    /// Returns the count of processed decks in <c>deck_queue</c> that are led by <paramref name="commanderName"/>.
    /// </summary>
    public Task<int> GetCommanderDeckCountAsync(string commanderName, CancellationToken cancellationToken = default)
        => _deckQueue.GetCommanderDeckCountAsync(commanderName, cancellationToken);

    /// <summary>
    /// Gets stored decks eligible for retention for one commander.
    /// </summary>
    internal Task<IReadOnlyList<RetentionCandidate>> GetRetentionCandidatesAsync(string commanderName, CancellationToken cancellationToken = default)
        => _deckQueue.GetRetentionCandidatesAsync(commanderName, cancellationToken);

    internal Task<IReadOnlyList<(long DeckQueueId, string SkipReason)>> GetPurgeCandidatesAsync(CancellationToken cancellationToken = default)
        => _deckQueue.GetPurgeCandidatesAsync(cancellationToken);

    internal Task<IReadOnlyList<(long DeckQueueId, string SkipReason)>> GetArchivedPurgeCandidatesAsync(CancellationToken cancellationToken = default)
        => _deckQueue.GetArchivedPurgeCandidatesAsync(cancellationToken);

    internal Task<int> CountPurgeCandidatesAsync(CancellationToken cancellationToken = default)
        => _deckQueue.CountPurgeCandidatesAsync(cancellationToken);

    internal Task<int> CountRetentionExcessAsync(int perCommanderCap, CancellationToken cancellationToken = default)
        => _deckQueue.CountRetentionExcessAsync(perCommanderCap, cancellationToken);

    /// <summary>
    /// Counts stored decks without captured metadata eligible for refresh.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of eligible decks.</returns>
    public Task<int> CountRefetchCandidatesAsync(CancellationToken cancellationToken = default)
        => _deckQueue.CountRefetchCandidatesAsync(cancellationToken);

    /// <summary>
    /// Counts pending stored decks without captured metadata.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of stored decks queued for refetch.</returns>
    public Task<int> CountQueuedForRefetchAsync(CancellationToken cancellationToken = default)
        => _deckQueue.CountQueuedForRefetchAsync(cancellationToken);

    /// <summary>
    /// Gets normalized commander keys with more retained candidates than the supplied minimum.
    /// </summary>
    internal Task<IReadOnlyList<string>> GetRetentionCommanderKeysAsync(int minimum, CancellationToken cancellationToken = default)
        => _deckQueue.GetRetentionCommanderKeysAsync(minimum, cancellationToken);

    /// <summary>
    /// Returns a paged slice of processed commander aggregates for the harvested-commanders admin grid.
    /// </summary>
    /// <param name="page">One-based page number.</param>
    /// <param name="pageSize">Maximum number of rows to return.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    public Task<IReadOnlyList<(string CommanderName, int DeckCount, string? LastProcessedUtc)>> GetPagedProcessedCommanderRowsAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
        => _deckQueue.GetPagedProcessedCommanderRowsAsync(page, pageSize, cancellationToken);

    /// <summary>
    /// Counts distinct processed commanders in the deck queue.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<int> GetDistinctProcessedCommanderCountAsync(CancellationToken cancellationToken = default)
        => _deckQueue.GetDistinctProcessedCommanderCountAsync(cancellationToken);

    /// <summary>Returns a filtered page of processed commander summaries.</summary>
    public Task<IReadOnlyList<(string CommanderName, int DeckCount, string? LastProcessedUtc)>> GetFilteredProcessedCommanderRowsAsync(int page, int pageSize, CommanderGridQuery query, CancellationToken cancellationToken = default)
        => _deckQueue.GetFilteredProcessedCommanderRowsAsync(page, pageSize, query, cancellationToken);

    /// <summary>Returns the number of filtered processed commander summaries.</summary>
    public Task<int> GetFilteredProcessedCommanderCountAsync(CommanderGridQuery query, CancellationToken cancellationToken = default)
        => _deckQueue.GetFilteredProcessedCommanderCountAsync(query, cancellationToken);

    /// <summary>
    /// Replaces all observations for a source with the provided rows.
    /// </summary>
    /// <param name="source">Source label for the data.</param>
    /// <param name="rows">Rows to persist.</param>
    /// <param name="board">Board name applied to each persisted row.</param>
    /// <param name="deckCount">Deck-count total applied to each persisted row.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    public Task ReplaceSourceRowsAsync(string source, IReadOnlyList<CategoryKnowledgeRow> rows, string board = "mainboard", int deckCount = 0, CancellationToken cancellationToken = default)
        => _cardCategory.ReplaceSourceRowsAsync(source, rows, board, deckCount, cancellationToken);

    /// <summary>
    /// Removes all cached observation and deck total rows for the provided source.
    /// </summary>
    /// <param name="source">Source label to remove.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    public Task DeleteSourceDataAsync(string source, CancellationToken cancellationToken = default)
        => _cardCategory.DeleteSourceDataAsync(source, cancellationToken);

    /// <summary>
    /// Removes stored rows for an illegal URL deck and records its rejection (RET-01, OQ4).
    /// </summary>
    public async Task RejectUrlDeckAsync(string urlSource, string deckId, string? commanderName, ArchidektDeckMetadata? metadata, string skipReason, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(urlSource) || !urlSource.StartsWith("archidekt_url:", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(deckId) || !ArchidektApiUrl.TryGetDeckId(urlSource["archidekt_url:".Length..], out var sourceDeckId) ||
            !string.Equals(sourceDeckId, deckId, StringComparison.Ordinal) ||
            skipReason is not (DeckSkipReasons.NotCommanderFormat or DeckSkipReasons.NoCommander or DeckSkipReasons.WrongSize))
        {
            throw new ArgumentException("The URL source, deck ID, and skip reason must describe an illegal Commander deck.");
        }

        var storedSources = await _cardCategory.GetSourceLabelsByPrefixAsync("archidekt_url:", cancellationToken).ConfigureAwait(false);
        var sources = storedSources.Where(source => ArchidektApiUrl.TryGetDeckId(source["archidekt_url:".Length..], out var storedDeckId) && string.Equals(storedDeckId, deckId, StringComparison.Ordinal))
            .Append(urlSource)
            .Append("archidekt_live:" + deckId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        await _cardCategory.RemoveDeckSourcesAsync(sources, new DeckContentHashWrite(deckId, null), cancellationToken).ConfigureAwait(false);
        await _deckQueue.MarkUrlDeckRejectedAsync(deckId, commanderName, metadata, skipReason, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Persists observed categories for a specific card occurrence.
    /// </summary>
    /// <param name="source">Data source label.</param>
    /// <param name="cardName">Card name.</param>
    /// <param name="categories">Categories to record.</param>
    /// <param name="quantity">Quantity observed.</param>
    /// <param name="board">Board name containing the observed card.</param>
    /// <param name="deckCountIncrement">Deck-total increment applied to the card totals for this observation.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task PersistObservedCategoriesAsync(string source, string cardName, IReadOnlyList<string> categories, int quantity = 1, string board = "mainboard", int deckCountIncrement = 0, CancellationToken cancellationToken = default)
        => _cardCategory.PersistObservedCategoriesAsync(source, cardName, categories, quantity, board, deckCountIncrement, cancellationToken);

    /// <summary>
    /// Persists URL-import observations atomically unless the deck is archived.
    /// </summary>
    public Task<UrlImportPersistResult> PersistUrlImportDeckAsync(string archidektDeckId, string source, IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken = default)
        => _cardCategory.PersistUrlImportDeckAsync(archidektDeckId, source, entries, cancellationToken);

    /// <summary>
    /// Persists the number of decks that contain the given card on the specified board.
    /// </summary>
    public Task PersistCardDeckTotalsAsync(string source, string cardName, string board = "mainboard", int deckCountIncrement = 1, CancellationToken cancellationToken = default)
        => _cardCategory.PersistCardDeckTotalsAsync(source, cardName, board, deckCountIncrement, cancellationToken);

    internal Task<(long? LastSourceId, int SourcesUpdated)> BackfillSourceHarvestedUtcBatchAsync(
        long afterSourceId, int batchSize, CancellationToken cancellationToken)
        => _cardCategory.BackfillSourceHarvestedUtcBatchAsync(afterSourceId, batchSize, cancellationToken);

    internal Task PersistDeckCategoryBatchAsync(
        string source,
        IReadOnlyList<(string CardName, string Category, string Board, int Quantity, int DeckCountIncrement)> observations,
        IReadOnlyList<(string CardName, string Board)> cardBoardTotals,
        CancellationToken cancellationToken = default)
        => _cardCategory.PersistDeckCategoryBatchAsync(source, observations, cardBoardTotals, cancellationToken);

    internal Task ReplaceDeckCategoryBatchAsync(
        string source,
        IReadOnlyList<(string CardName, string Category, string Board, int Quantity, int DeckCountIncrement)> observations,
        IReadOnlyList<(string CardName, string Board)> cardBoardTotals,
        DeckContentHashWrite? contentHashWrite,
        CancellationToken cancellationToken = default)
        => _cardCategory.ReplaceDeckCategoryBatchAsync(source, observations, cardBoardTotals, contentHashWrite, cancellationToken);

    /// <summary>
    /// Retrieves deck totals for the card, optionally filtered by board.
    /// Published PostgreSQL totals reflect the last completed board-role rebuild.
    /// </summary>
    public Task<CardDeckTotals> GetCardDeckTotalsAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default)
        => _cardCategory.GetCardDeckTotalsAsync(cardName, boardFilter, cancellationToken);

    /// <summary>
    /// Checks whether the repository already contains entries for the source.
    /// </summary>
    /// <param name="source">Source label to check.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    public Task<bool> HasSourceDataAsync(string source, CancellationToken cancellationToken = default)
        => _cardCategory.HasSourceDataAsync(source, cancellationToken);

    /// <summary>
    /// Inserts new deck IDs into the queue for processing.
    /// </summary>
    /// <param name="deckIds">Deck IDs to enqueue.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<int> AddDeckIdsAsync(IEnumerable<string> deckIds, CancellationToken cancellationToken = default)
        => _deckQueue.AddDeckIdsAsync(deckIds, cancellationToken);

    /// <summary>
    /// Gets the next batch of deck IDs that have not been processed or skipped.
    /// </summary>
    /// <param name="count">Maximum number of deck IDs to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<IReadOnlyList<string>> GetNextUnprocessedDeckIdsAsync(int count, CancellationToken cancellationToken = default)
        => _deckQueue.GetNextUnprocessedDeckIdsAsync(count, cancellationToken);

    /// <summary>
    /// Records a transient import failure and returns whether the deck was skipped after its third failure.
    /// </summary>
    public Task<bool> RecordTransientDeckFailureAsync(string deckId, CancellationToken cancellationToken = default)
        => _deckQueue.RecordTransientDeckFailureAsync(deckId, cancellationToken);

    /// <summary>
    /// Inserts listing rows and requeues a known deck only when its listing updatedAt is newer, to the second,
    /// than its stored or last-seen value. Pending rows are untouched.
    /// </summary>
    /// <param name="rows">Listing rows to insert or evaluate for refresh.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The counts of new IDs and refreshes requeued.</returns>
    public Task<ListingUpsertResult> AddListingRowsAsync(IReadOnlyList<ArchidektListingDeck> rows, CancellationToken cancellationToken = default)
        => _deckQueue.AddListingRowsAsync(rows, cancellationToken);

    /// <summary>
    /// Returns refresh-requeued rows only, in FIFO order.
    /// </summary>
    /// <param name="limit">Maximum number of deck IDs to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Refresh-requeued deck IDs in FIFO order.</returns>
    public Task<IReadOnlyList<string>> GetNextRefreshDeckIdsAsync(int limit, CancellationToken cancellationToken = default)
        => _deckQueue.GetNextRefreshDeckIdsAsync(limit, cancellationToken);

    /// <summary>
    /// Retrieves the total number of unprocessed deck IDs.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<int> GetUnprocessedCountAsync(CancellationToken cancellationToken = default)
        => _deckQueue.GetUnprocessedCountAsync(cancellationToken);

    /// <summary>
    /// Determines whether the unprocessed deck queue exceeds a threshold.
    /// </summary>
    /// <param name="threshold">Exclusive queue threshold.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<bool> HasMoreThanUnprocessedDecksAsync(int threshold, CancellationToken cancellationToken = default)
        => _deckQueue.HasMoreThanUnprocessedDecksAsync(threshold, cancellationToken);

    /// <summary>
    /// Counts the number of decks that have been processed.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<int> GetProcessedDeckCountAsync(CancellationToken cancellationToken = default)
        => _deckQueue.GetProcessedDeckCountAsync(cancellationToken);

    /// <summary>
    /// Gets the next recent Archidekt search page to crawl after page one.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<int> GetRecentDeckCrawlPageAsync(CancellationToken cancellationToken = default)
        => _deckQueue.GetRecentDeckCrawlPageAsync(cancellationToken);

    /// <summary>
    /// Persists the next recent Archidekt search page to crawl.
    /// </summary>
    /// <param name="page">Page number to store.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task SetRecentDeckCrawlPageAsync(int page, CancellationToken cancellationToken = default)
        => _deckQueue.SetRecentDeckCrawlPageAsync(page, cancellationToken);

    /// <summary>
    /// Marks a single deck as processed and captures its commander identity in the
    /// same UPDATE so the harvest stats panel (Plan 06 top-10 commanders) can read
    /// <c>deck_queue.commander_name</c> directly without joining
    /// <c>card_category_observations</c> (Phase 7 D-17). NULL <paramref name="commanderName"/>
    /// writes SQL NULL — the top-N query already filters <c>commander_name IS NOT NULL</c>.
    /// </summary>
    /// <param name="deckId">Deck ID to update.</param>
    /// <param name="commanderName">Commander card name extracted from the imported deck, or null on skip / unknown.</param>
    /// <param name="skip">Whether the deck should be marked as skipped after failure.</param>
    /// <param name="metadata">Captured Archidekt metadata, or null when no capture occurred.</param>
    /// <param name="skipReason">Reason recorded when the deck is skipped.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task MarkDeckProcessedAsync(
        string deckId,
        string? commanderName,
        bool skip = false,
        ArchidektDeckMetadata? metadata = null,
        string? skipReason = null,
        CancellationToken cancellationToken = default)
        => _deckQueue.MarkDeckProcessedAsync(
            deckId,
            commanderName,
            skip: skip,
            metadata: metadata,
            skipReason: skipReason,
            cancellationToken: cancellationToken);

    /// <summary>
    /// Archives stored rows for a deck Archidekt confirms is absent, or marks an unstored row terminal.
    /// </summary>
    /// <param name="deckId">The Archidekt deck identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>One when live rows were archived; otherwise zero.</returns>
    internal async Task<int> RetireNotFoundDeckAsync(string deckId, CancellationToken cancellationToken = default)
    {
        var deckQueueId = await _deckQueue.GetDeckQueueIdAsync(deckId, cancellationToken).ConfigureAwait(false);
        if (deckQueueId is null)
        {
            return 0;
        }

        var archived = await _cardCategory.RemoveStoredDecksAsync([(deckQueueId.Value, DeckSkipReasons.NotFound)], cancellationToken).ConfigureAwait(false);
        if (archived != 0)
        {
            return archived;
        }

        await _deckQueue.MarkDeckProcessedAsync(deckId, commanderName: null, skip: true, metadata: null, skipReason: DeckSkipReasons.NotFound, cancellationToken: cancellationToken).ConfigureAwait(false);
        return 0;
    }

    /// <summary>
    /// Gets the stored canonical content hash for a queued Archidekt deck.
    /// </summary>
    /// <param name="deckId">Deck ID to read.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task<string?> GetContentHashAsync(string deckId, CancellationToken cancellationToken = default)
        => _deckQueue.GetContentHashAsync(deckId, cancellationToken);

    internal Task RefreshRetentionCoreFingerprintAsync(string deckId, string contentHash, string fingerprint, CancellationToken cancellationToken)
        => _cardCategory.RefreshRetentionCoreFingerprintAsync(deckId, contentHash, fingerprint, cancellationToken);

    /// <summary>
    /// Gets canonical content hashes for queued Archidekt decks keyed by <c>deck_queue.id</c>.
    /// Missing rows are absent from the returned dictionary; existing rows with no hash map to null.
    /// </summary>
    public Task<IReadOnlyDictionary<long, string?>> GetContentHashesByIdsAsync(
        IReadOnlyCollection<long> deckQueueIds,
        CancellationToken cancellationToken = default)
        => _deckQueue.GetContentHashesByIdsAsync(deckQueueIds, cancellationToken);

    /// <summary>
    /// Sets the stored canonical content hash for a queued Archidekt deck; passing null clears it.
    /// </summary>
    /// <param name="deckId">Deck ID to update.</param>
    /// <param name="hash">Hash value to store, or null to clear the stored hash.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task SetContentHashAsync(string deckId, string? hash, CancellationToken cancellationToken = default)
        => _deckQueue.SetContentHashAsync(deckId, hash, cancellationToken);

    /// <summary>Gets the retention fingerprint stored for a pruned deck.</summary>
    public Task<string?> GetRetentionCoreHashAsync(string deckId, CancellationToken cancellationToken = default)
        => _deckQueue.GetRetentionCoreHashAsync(deckId, cancellationToken);

    /// <summary>Clears the retention fingerprint after a deck's core changes.</summary>
    public Task ClearRetentionCoreHashAsync(string deckId, CancellationToken cancellationToken = default)
        => _deckQueue.ClearRetentionCoreHashAsync(deckId, cancellationToken);

    /// <summary>
    /// Removes stored live-deck rows and records their retention state.
    /// </summary>
    public Task<int> RemoveStoredDecksAsync(IReadOnlyList<(long DeckQueueId, string SkipReason)> removals, CancellationToken cancellationToken = default)
        => _cardCategory.RemoveStoredDecksAsync(removals, cancellationToken);

    /// <summary>
    /// B2 / D-17: idempotently records a URL-imported deck as processed with its commander name.
    /// Mirrors the <see cref="AddDeckIdsAsync"/> UPSERT idiom but always lands processed=1
    /// (URL flow has no queueing step) so Plan 04 SubmitUrl can ship a deck_queue row in one
    /// round-trip and SC #2 ("commander appears in top-commanders list after URL submit") is
    /// provable. <c>COALESCE(excluded.commander_name, deck_queue.commander_name)</c> preserves
    /// a previously-captured name if a re-import fails to extract one.
    /// </summary>
    /// <param name="deckId">Archidekt deck ID validated upstream by ArchidektApiUrl.TryGetDeckId.</param>
    /// <param name="commanderName">Commander name extracted from the imported deck, or null when extraction failed.</param>
    /// <param name="metadata">Captured Archidekt metadata, or null when no capture occurred.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task MarkUrlDeckProcessedAsync(
        string deckId,
        string? commanderName,
        ArchidektDeckMetadata? metadata = null,
        CancellationToken cancellationToken = default)
        => _deckQueue.MarkUrlDeckProcessedAsync(deckId, commanderName, metadata, cancellationToken);

    /// <summary>
    /// Marks the provided deck IDs as processed, optionally skipping them.
    /// </summary>
    /// <param name="deckIds">Deck IDs to update.</param>
    /// <param name="skip">Whether the decks should be skipped after failure.</param>
    /// <param name="skipReason">Reason recorded when the decks are skipped.</param>
    /// <param name="preserveRetention">Whether retained decks preserve their retention skip reason for fetch-failure and not-found marks.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task MarkDecksProcessedAsync(IEnumerable<string> deckIds, bool skip = false, string? skipReason = null, bool preserveRetention = true, CancellationToken cancellationToken = default)
        => _deckQueue.MarkDecksProcessedAsync(deckIds, skip, skipReason, preserveRetention, cancellationToken);

}
