using System.Data.Common;
using System.Diagnostics;
using Dapper;
using DeckFlow.Core.Knowledge.MeasuredStyleExtraction;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Core.Reporting;
using DeckFlow.Core.Storage;

namespace DeckFlow.Core.Knowledge;

/// <summary>
/// Owns card_category_observations, card_deck_totals, sources, and cards read/query/upsert
/// operations, plus filtering and normalization helpers.
/// </summary>
internal sealed partial class CardCategoryRepository
{
    internal const int DeckArchiveLockClass = 717;

    // Why: tests inject a transaction failure after archive subtraction has begun.
    internal Action? UnarchiveFault { get; set; }
    internal Action<System.Data.Common.DbConnection, System.Data.Common.DbTransaction>? FoldFault { get; set; }
    internal Func<Task>? CategoryCountsRead { get; set; }
    internal Func<Task>? UrlImportBeforeWrite { get; set; }
    internal Func<Task>? FoldAfterArchiveLocks { get; set; }

    internal const string ArchidektLiveSourcePrefix = "archidekt_live:";
    private readonly RelationalDatabaseConnection _connectionInfo;
    private readonly CategoryCacheSchema _schema;

    // Why: a bounded batch lookup lets callers fail open instead of consuming the analysis time budget.
    internal int CategoriesBatchCommandTimeoutSeconds { get; set; } = 3;

    // Why: free-text tags seen on fewer than five decks are noise; see the plan's Dropped-tag check.
    internal int MinObservationRows { get; set; } = CategoryCacheSchema.DefaultMinObservationRows;

    // Why: tags under 1/2000 of the card's top tag are crowd noise on staples (Sol Ring "finisher" 6 of 148,549);
    // legit wincon tags measured at >= 0.3% of top; see the plan's "F3 step 2".
    internal int ObservationShareDenominator { get; set; } = 2000;

    /// <summary>
    /// Initializes the card-category collaborator.
    /// </summary>
    /// <param name="connectionInfo">Provider and connection string details for the knowledge database.</param>
    /// <param name="schema">Shared schema collaborator used to initialize tables on first access.</param>
    internal CardCategoryRepository(RelationalDatabaseConnection connectionInfo, CategoryCacheSchema schema)
    {
        _connectionInfo = connectionInfo;
        _schema = schema;
    }

    /// <summary>
    /// Retrieves previously observed categories for the specified card.
    /// </summary>
    /// <param name="cardName">Card name to look up.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    internal async Task<IReadOnlyList<string>> GetCategoriesAsync(string cardName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardName);
        await _schema.EnsureSchemaAsync(cancellationToken);

        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);

        var categories = await connection.QueryAsync<string>(new CommandDefinition(
            """
            SELECT category FROM (
                SELECT o.category
                FROM card_category_observations o
                JOIN cards c ON c.id = o.card_id
                WHERE c.normalized_card_name = @normalized
                UNION
                SELECT a.category
                FROM card_category_archive a
                JOIN cards c ON c.id = a.card_id
                WHERE c.normalized_card_name = @normalized
            ) labels
            ORDER BY LOWER(category), category
            """,
            new { normalized = CardNormalizer.Normalize(cardName) },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return CategoryFilter.IncludedOrFallback(categories);
    }

    /// <summary>
    /// Retrieves the processed-deck-only corpus baseline for category lift calculations on the selected boards.
    /// </summary>
    internal async Task<GlobalCategoryBaseline> GetBoardAwareGlobalCategoryBaselineAsync(
        IReadOnlyCollection<string> boards,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(boards);
        var normalizedBoards = boards.Select(NormalizeBoard).Distinct(StringComparer.Ordinal).ToArray();
        await _schema.EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        var boardMembership = _connectionInfo.IsPostgres ? "= ANY(@boards)" : "IN @boards";
        var rows = await connection.QueryAsync<BoardCategoryBaselineRow>(new CommandDefinition(
            $"""
            SELECT DISTINCT q.id AS DeckId, o.category AS Category
            FROM card_deck_totals t
            JOIN sources s ON s.id = t.source_id
            JOIN deck_queue q ON q.id = s.deck_queue_id AND q.processed = 1 AND q.skipped = 0
            LEFT JOIN card_category_observations o
                ON o.source_id = t.source_id AND o.card_id = t.card_id AND o.board = t.board
            WHERE t.board {boardMembership};
            """,
            new { boards = normalizedBoards },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        var decksWithCategory = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var decksWithCategoryPair = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var totalDecks = 0;
        foreach (var deck in rows.GroupBy(row => row.DeckId))
        {
            totalDecks++;
            var categories = CategoryCounter.NormalizeEligibleCategories(deck.Select(row => row.Category).OfType<string>());
            for (var left = 0; left < categories.Count; left++)
            {
                var category = categories[left];
                decksWithCategory[category] = decksWithCategory.GetValueOrDefault(category) + 1;
                for (var right = left + 1; right < categories.Count; right++)
                {
                    var pair = BuildCategoryPairKey(category, categories[right]);
                    decksWithCategoryPair[pair] = decksWithCategoryPair.GetValueOrDefault(pair) + 1;
                }
            }
        }

        return new GlobalCategoryBaseline
        {
            TotalDecks = totalDecks,
            DecksWithCategory = decksWithCategory,
            DecksWithCategoryPair = decksWithCategoryPair
        };
    }

    /// <summary>
    /// Retrieves the processed-deck-only corpus baseline used for category lift calculations.
    /// </summary>
    internal async Task<GlobalCategoryBaseline> GetGlobalCategoryBaselineAsync(CancellationToken cancellationToken = default)
    {
        await _schema.EnsureSchemaAsync(cancellationToken);

        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);

        var rows = await connection.QueryAsync<GlobalCategoryBaselineRow>(new CommandDefinition(
            """
            WITH deck_categories AS (
                SELECT DISTINCT q.id AS deck_id, o.category
                FROM card_category_observations o
                JOIN sources s ON s.id = o.source_id
                JOIN deck_queue q ON q.id = s.deck_queue_id AND q.processed = 1 AND q.skipped = 0
            ),
            total_decks AS (
                SELECT COUNT(DISTINCT deck_id) AS deck_count
                FROM deck_categories
            ),
            category_counts AS (
                SELECT category, COUNT(DISTINCT deck_id) AS deck_count
                FROM deck_categories
                GROUP BY category
            ),
            pair_counts AS (
                SELECT dc1.category AS category_a, dc2.category AS category_b, COUNT(DISTINCT dc1.deck_id) AS deck_count
                FROM deck_categories dc1
                JOIN deck_categories dc2 ON dc2.deck_id = dc1.deck_id AND dc1.category < dc2.category
                GROUP BY dc1.category, dc2.category
            )
            SELECT 'total' AS row_type, CAST(NULL AS TEXT) AS category_a, CAST(NULL AS TEXT) AS category_b, deck_count
            FROM total_decks
            UNION ALL
            SELECT 'category', category, CAST(NULL AS TEXT), deck_count
            FROM category_counts
            UNION ALL
            SELECT 'pair', category_a, category_b, deck_count
            FROM pair_counts;
            """,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        var decksWithCategory = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var decksWithCategoryPair = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var totalDecks = 0;

        foreach (var row in rows)
        {
            switch (row.RowType)
            {
                case "total":
                    totalDecks = checked((int)row.DeckCount);
                    break;
                case "category" when CategoryFilter.IsIncluded(row.CategoryA):
                    decksWithCategory[row.CategoryA!] = checked((int)row.DeckCount);
                    break;
                case "pair" when CategoryFilter.IsIncluded(row.CategoryA) && CategoryFilter.IsIncluded(row.CategoryB):
                    decksWithCategoryPair[BuildCategoryPairKey(row.CategoryA!, row.CategoryB!)] = checked((int)row.DeckCount);
                    break;
            }
        }

        return new GlobalCategoryBaseline
        {
            TotalDecks = totalDecks,
            DecksWithCategory = decksWithCategory,
            DecksWithCategoryPair = decksWithCategoryPair
        };
    }

    /// <summary>
    /// Retrieves per-category deck counts for the specified card, keyed by canonical category label.
    /// On PostgreSQL, published counts are as fresh as the last completed board-role rebuild.
    /// </summary>
    /// <param name="cardName">Card name to look up.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    internal async Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsAsync(string cardName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardName);
        await _schema.EnsureSchemaAsync(cancellationToken);

        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);

        var normalized = CardNormalizer.Normalize(cardName);
        if (_connectionInfo.IsPostgres)
        {
            var published = await ReadPublishedCategoryDeckCountsAsync(connection, normalized, cancellationToken);
            if (published.Count > 0)
            {
                return published;
            }
        }

        // Why: missing summary rows can mean there is no published build, the card is new, or its labels are all generic.
        return await ReadLiveCategoryDeckCountsAsync(connection, normalized, cancellationToken);
    }

    internal async Task<IReadOnlyDictionary<string, int>> GetLiveCategoryDeckCountsForTestsAsync(
        string cardName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardName);
        await _schema.EnsureSchemaAsync(cancellationToken);

        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);
        return await ReadLiveCategoryDeckCountsAsync(connection, CardNormalizer.Normalize(cardName), cancellationToken);
    }

    private async Task<IReadOnlyDictionary<string, int>> ReadLiveCategoryDeckCountsAsync(
        DbConnection connection, string normalized, CancellationToken cancellationToken)
    {
        var rows = (await connection.QueryAsync<CategoryDeckCountRow>(new CommandDefinition(
            """
            SELECT o.source_id AS SourceId, o.card_id AS CardId, o.board AS Board, o.category AS Category, SUM(o.deck_count) AS DeckCount, 0 AS IsArchive, 0 AS IncludedDeckCount, 0 AS FallbackDeckCount, 0 AS IncludedLabelRows
            FROM card_category_observations o
            JOIN cards c ON c.id = o.card_id
            JOIN card_deck_totals t
              ON t.source_id = o.source_id
             AND t.card_id = o.card_id
             AND t.board = o.board
            WHERE c.normalized_card_name = @normalized
            GROUP BY o.source_id, o.card_id, o.board, o.category
            UNION ALL
            SELECT 0 AS SourceId, a.card_id AS CardId, a.board AS Board, a.canonical_category AS Category, 0 AS DeckCount,
                   1 AS IsArchive, a.included_deck_count AS IncludedDeckCount, a.fallback_deck_count AS FallbackDeckCount, a.included_label_rows AS IncludedLabelRows
            FROM card_category_deck_archive a JOIN cards c ON c.id = a.card_id
            WHERE c.normalized_card_name = @normalized;
            """,
            new { normalized },
            cancellationToken: cancellationToken)).ConfigureAwait(false)).ToArray();

        if (CategoryCountsRead is { } afterRead) await afterRead();
        return CategoryDeckCountAggregation.Read(
            rows.Where(row => row.IsArchive == 0).Select(row => new CategoryDeckCountAggregation.LiveRow(row.SourceId, row.CardId, row.Board, row.Category, row.DeckCount)).ToArray(),
            rows.Where(row => row.IsArchive == 1).Select(row => new CategoryDeckCountAggregation.ArchiveRow
            {
                CardId = row.CardId,
                CanonicalCategory = row.Category,
                Board = row.Board,
                IncludedDeckCount = row.IncludedDeckCount,
                FallbackDeckCount = row.FallbackDeckCount,
                IncludedLabelRows = row.IncludedLabelRows
            }).ToArray());
    }

    /// <summary>
    /// Resolves categories for many cards in one round-trip from the summary, including only pairs
    /// with at least <see cref="MinObservationRows"/> observation rows. A tag must also have at least
    /// 1/<see cref="ObservationShareDenominator"/> of the observation rows of the same card's top tag.
    /// Unlike the unthresholded single-card <see cref="GetCategoriesAsync"/>, this excludes rare tags.
    /// Returns a dictionary
    /// keyed by the ORIGINAL requested name (case-insensitive) so the caller can look each spell up by
    /// the same string it passed in. Every distinct input name gets an entry — including cards with no
    /// qualifying summary rows, which receive <see cref="CategoryFilter.IncludedOrFallback"/>'s fallback.
    /// Blank names are skipped.
    /// </summary>
    /// <param name="cardNames">Card names to resolve (display spellings; duplicates share one lookup).</param>
    /// <param name="timingReporter">Optional callback for reporting lookup step timings.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    internal async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(
        IReadOnlyCollection<string> cardNames,
        Action<string, long, int>? timingReporter = null,
        CancellationToken cancellationToken = default)
        => await GetCategoriesForNamesAsync(cardNames, options: null, timingReporter, cancellationToken).ConfigureAwait(false);

    internal async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(
        IReadOnlyCollection<string> cardNames,
        CategoryLookupOptions? options,
        Action<string, long, int>? timingReporter = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cardNames);

        // Distinct normalized keys to query; two spellings of one card collapse to a single key.
        var normalizedKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in cardNames)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                normalizedKeys.Add(CardNormalizer.Normalize(name));
            }
        }

        var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        if (normalizedKeys.Count == 0)
        {
            return result;
        }

        var stopwatch = Stopwatch.StartNew();
        await _schema.EnsureSchemaAsync(cancellationToken);
        timingReporter?.Invoke("EnsureSchemaAsync", stopwatch.ElapsedMilliseconds, normalizedKeys.Count);
        await using var connection = CreateConnection();
        stopwatch.Restart();
        await connection.OpenAsync(cancellationToken);
        timingReporter?.Invoke("OpenAsync", stopwatch.ElapsedMilliseconds, normalizedKeys.Count);

        // Why: Dapper binds lists as arrays on Npgsql, so PostgreSQL requires ANY instead of IN.
        var membershipOperator = _connectionInfo.IsPostgres ? "= ANY(@normalized)" : "IN @normalized";
        stopwatch.Restart();
        var qualifiedBackfilled = MinObservationRows >= CategoryCacheSchema.DefaultMinObservationRows
            && await _schema.IsCardCategoryQualifiedBackfilledAsync(
                cancellationToken,
                CategoriesBatchCommandTimeoutSeconds).ConfigureAwait(false);
        var rows = await connection.QueryAsync<CardCategoryNameRow>(new CommandDefinition(
            BuildCategoryLookupSql(
                membershipOperator, qualifiedBackfilled ? "card_category_qualified" : "card_category_summary"),
            new { normalized = normalizedKeys.ToList(), minObservationRows = MinObservationRows, shareDenominator = ObservationShareDenominator },
            commandTimeout: CategoriesBatchCommandTimeoutSeconds,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        timingReporter?.Invoke("QueryAsync", stopwatch.ElapsedMilliseconds, normalizedKeys.Count);

        var categoriesByNormalized = rows
            .GroupBy(row => row.NormalizedCardName, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => options is null
                    ? group.OrderBy(row => row.Category, StringComparer.OrdinalIgnoreCase)
                        .Select(row => row.Category)
                    : SelectMeaningfulCategories(group, options),
                StringComparer.Ordinal);

        // Re-key by the caller's ORIGINAL spelling (re-normalizing to find its row set), so a spell can be
        // looked up by the same string it was passed in as. Every distinct requested name gets an entry,
        // and a card without qualifying summary rows still receives IncludedOrFallback's fallback.
        foreach (var name in cardNames)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var raw = categoriesByNormalized.TryGetValue(CardNormalizer.Normalize(name), out var cats)
                ? cats
                : Enumerable.Empty<string>();
            result[name] = CategoryFilter.IncludedOrFallback(raw);
        }

        return result;
    }

    // Why: the Postgres plan test EXPLAINs this exact text to verify the indexed batch query plan.
    // The min-rows filter runs before the window: windowing unfiltered rows spilled to disk in prod
    // (4.3 s vs 33 ms), and filtering first leaves each card's MAX unchanged.
    internal static string BuildCategoryLookupSql(string membershipOperator)
        => BuildCategoryLookupSql(membershipOperator, "card_category_qualified");

    internal static string BuildCategoryLookupSql(string membershipOperator, string summaryTable)
        => $"""
            SELECT s.normalized_card_name AS NormalizedCardName,
                   s.category AS Category,
                   s.observation_rows + s.archived_rows AS ObservationRows
            FROM (
                SELECT c.normalized_card_name, s.card_id, s.category, s.observation_rows, s.archived_rows,
                    MAX(s.observation_rows + s.archived_rows) OVER (PARTITION BY s.card_id) AS top_observation_rows
                FROM {summaryTable} s
                JOIN cards c ON c.id = s.card_id
                WHERE c.normalized_card_name {membershipOperator}
                  AND s.observation_rows + s.archived_rows >= @minObservationRows
            ) s
            WHERE (CAST(s.observation_rows AS BIGINT) + s.archived_rows) * @shareDenominator >= s.top_observation_rows
            ORDER BY s.normalized_card_name, LOWER(s.category), s.category
            """;

    private static IEnumerable<string> SelectMeaningfulCategories(
        IEnumerable<CardCategoryNameRow> rows,
        CategoryLookupOptions options)
    {
        var includedRows = rows.Where(row => CategoryFilter.IsIncluded(row.Category)).ToList();
        var totalObservationRows = includedRows.Sum(row => row.ObservationRows);

        return includedRows
            .Where(row => row.ObservationRows >= totalObservationRows * options.MinimumObservationShare)
            .OrderByDescending(row => row.ObservationRows)
            .ThenBy(row => row.Category, StringComparer.OrdinalIgnoreCase)
            .Take(options.MaximumCategoriesPerCard)
            .Select(row => row.Category);
    }

    /// <summary>
    /// Retrieves detail rows for a card, including display name and count.
    /// </summary>
    /// <param name="cardName">Card name to query.</param>
    /// <param name="boardFilter">Optional board name to filter the category rows.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    // Why: live-only; CategoryKnowledgeRepository has the single call site and no other caller consumes these rows.
    internal async Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCardAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardName);
        await _schema.EnsureSchemaAsync(cancellationToken);

        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);

        var queryTemplate = """
            SELECT o.category, o.card_name, SUM(o.count) AS total, SUM(o.deck_count) AS deck_total
            FROM card_category_observations o
            JOIN cards c ON c.id = o.card_id
            WHERE c.normalized_card_name = @normalized
            {0}
            GROUP BY o.category, o.card_name
            ORDER BY total DESC, LOWER(o.category), o.category;
        """;
        var filterClause = boardFilter is null
            ? string.Empty
            : "AND o.board = @board";
        var rawRows = await connection.QueryAsync<CategoryKnowledgeAggregateRow>(new CommandDefinition(
            string.Format(queryTemplate, filterClause),
            new
            {
                normalized = CardNormalizer.Normalize(cardName),
                board = boardFilter is null ? null : NormalizeBoard(boardFilter)
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        var rows = rawRows
            .Select(row => new CategoryKnowledgeRow(row.Category, row.CardName, checked((int)row.Total), checked((int)row.DeckTotal)))
            .ToList();

        return FilterGenericCategoryRowsWithFallback(rows);
    }

    /// <summary>
    /// Returns all card-category observations from decks led by <paramref name="commanderName"/>,
    /// aggregated across every harvested deck that has this commander in the commander zone.
    /// </summary>
    internal async Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(string commanderName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commanderName);
        await _schema.EnsureSchemaAsync(cancellationToken);

        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);

        var rawRows = await connection.QueryAsync<CategoryKnowledgeAggregateRow>(new CommandDefinition(
            """
            SELECT o.category, o.card_name, SUM(o.count) AS total, COUNT(DISTINCT q.id) AS deck_total
            FROM card_category_observations o
            JOIN sources s ON s.id = o.source_id
            JOIN deck_queue q ON q.id = s.deck_queue_id
            WHERE LOWER(q.commander_name) = LOWER(@commanderName)
              AND q.processed = 1 AND q.skipped = 0
            GROUP BY o.category, o.card_name
            ORDER BY total DESC, LOWER(o.category), o.category;
            """,
            new { commanderName },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        var rows = rawRows
            .Select(row => new CategoryKnowledgeRow(row.Category, row.CardName, checked((int)row.Total), checked((int)row.DeckTotal)))
            .ToList();

        return FilterGenericCategoryRowsWithFallback(rows);
    }

    internal async Task<IReadOnlyList<CategoryKnowledgeRow>> GetCategoryRowsForCommanderAsync(
        string commanderName, int maxRows, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxRows);
        var rows = await GetCategoryRowsForCommanderAsync(commanderName, cancellationToken);
        return rows.Count <= (long)maxRows + 1 ? rows : rows.Take(maxRows + 1).ToArray();
    }

    internal async Task<IReadOnlyDictionary<string, int>> GetCategoryDeckCountsForCommanderAsync(
        string commanderName, CancellationToken cancellationToken = default)
        => (await GetCommanderCategoryKnowledgeAsync(commanderName, cancellationToken)).DeckCountsByCanonicalKey;

    internal async Task<CommanderCategoryKnowledge> GetCommanderCategoryKnowledgeAsync(
        string commanderName, CancellationToken cancellationToken = default)
    {
        // Why: deck counts only count (card, category) pairs that survive the row filter, so loading the rows once
        // serves both results; the commander page needs both and used to run the aggregate query twice.
        var rows = await GetCategoryRowsForCommanderAsync(commanderName, cancellationToken);
        var counts = await CountCategoryDecksForCommanderAsync(commanderName, rows, cancellationToken);
        return new CommanderCategoryKnowledge(rows, counts);
    }

    private async Task<IReadOnlyDictionary<string, int>> CountCategoryDecksForCommanderAsync(
        string commanderName, IReadOnlyList<CategoryKnowledgeRow> rows, CancellationToken cancellationToken)
    {
        var eligible = rows.Select(row => (row.CardName, row.Category)).ToHashSet();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var deckKeys = new HashSet<string>(StringComparer.Ordinal);
        long? currentDeck = null;

        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT DISTINCT q.id, o.card_name, o.category
            FROM card_category_observations o
            JOIN sources s ON s.id = o.source_id
            JOIN deck_queue q ON q.id = s.deck_queue_id
            WHERE LOWER(q.commander_name) = LOWER(@commanderName)
              AND q.processed = 1 AND q.skipped = 0
            ORDER BY q.id;
            """;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "commanderName";
        parameter.Value = commanderName;
        command.Parameters.Add(parameter);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var deckId = reader.GetInt64(0);
            if (currentDeck != deckId)
            {
                FlushDeck();
                currentDeck = deckId;
            }

            var cardName = reader.GetString(1);
            var category = reader.GetString(2);
            if (!string.IsNullOrWhiteSpace(category) && eligible.Contains((cardName, category)))
            {
                deckKeys.Add(CategoryCanonicalizer.CanonicalKey(category));
            }
        }

        FlushDeck();
        return counts;

        void FlushDeck()
        {
            foreach (var key in deckKeys)
            {
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }

            deckKeys.Clear();
        }
    }

    internal async Task<IReadOnlyList<CategoryDeckMembership>> GetCategoryDeckMembershipForCommanderAsync(
        string commanderName,
        string? boardFilter = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commanderName);
        await _schema.EnsureSchemaAsync(cancellationToken);

        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);

        var queryTemplate = """
            SELECT DISTINCT o.category AS Category, o.card_name AS CardName, q.id AS DeckId
            FROM card_category_observations o
            JOIN sources s ON s.id = o.source_id
            JOIN deck_queue q ON q.id = s.deck_queue_id
            WHERE LOWER(q.commander_name) = LOWER(@commanderName)
              AND q.processed = 1 AND q.skipped = 0
              {0};
            """;
        var filterClause = boardFilter is null
            ? string.Empty
            : "AND o.board = @board";
        var memberships = await connection.QueryAsync<CategoryDeckMembership>(new CommandDefinition(
            string.Format(queryTemplate, filterClause),
            new
            {
                commanderName,
                board = boardFilter is null ? null : NormalizeBoard(boardFilter)
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return FilterGenericMembershipWithFallback(memberships.ToList());
    }

    internal async Task<IReadOnlyList<CommanderDeckCard>> GetDeckCardsForCommanderAsync(
        string commanderName,
        IReadOnlyCollection<string>? boards = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commanderName);
        var normalizedBoards = boards?.Select(NormalizeBoard).Distinct(StringComparer.Ordinal).ToArray();
        await _schema.EnsureSchemaAsync(cancellationToken);

        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);

        // Category labels must not decide deck membership. Per-card totals also cover untagged cards.
        var queryTemplate = """
            SELECT DISTINCT q.id AS DeckId, c.display_name AS CardName, t.board AS Board
            FROM card_deck_totals t
            JOIN cards c ON c.id = t.card_id
            JOIN sources s ON s.id = t.source_id
            JOIN deck_queue q ON q.id = s.deck_queue_id
            WHERE LOWER(q.commander_name) = LOWER(@commanderName)
              AND q.processed = 1 AND q.skipped = 0
              {0};
            """;
        var boardMembership = _connectionInfo.IsPostgres ? "= ANY(@boards)" : "IN @boards";
        var filterClause = normalizedBoards is null ? string.Empty : $"AND t.board {boardMembership}";
        var deckCards = await connection.QueryAsync<CommanderDeckCard>(new CommandDefinition(
            string.Format(queryTemplate, filterClause),
            new
            {
                commanderName,
                boards = normalizedBoards
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return deckCards.ToList();
    }

    /// <summary>
    /// Replaces all observations for a source with the provided rows.
    /// </summary>
    /// <param name="source">Source label for the data.</param>
    /// <param name="rows">Rows to persist.</param>
    /// <param name="board">Board name applied to each persisted row.</param>
    /// <param name="deckCount">Deck-count total applied to each persisted row.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    internal async Task ReplaceSourceRowsAsync(string source, IReadOnlyList<CategoryKnowledgeRow> rows, string board = "mainboard", int deckCount = 0, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        if (rows is null)
        {
            return;
        }

        await _schema.EnsureSchemaAsync(cancellationToken);
        await _schema.EnsureCardCategoryQualifiedBackfilledAsync(cancellationToken);
        await DeadlockRetry.ExecuteAsync(async () =>
        {
            await using var connection = CreateConnection();
            await connection.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            var sourceId = rows.Count == 0
                ? await ResolveSourceIdForWriteAsync(connection, transaction, source, cancellationToken)
                : await ResolveSourceIdAsync(connection, transaction, source, cancellationToken);
            if (sourceId is null)
            {
                await transaction.CommitAsync(cancellationToken);
                return;
            }

            var cardIds = await ResolveCardIdsAsync(connection, transaction, rows.Select(row => row.CardName), cancellationToken);
            var deltas = new CategoryWriteOrder();
            await DeleteCategoryObservationsForSourceAsync(connection, transaction, sourceId.Value, deltas, cancellationToken);
            var normalizedBoard = NormalizeBoard(board);
            var lastSeenUtc = DateTime.UtcNow;
            var validRows = rows.Where(value => !string.IsNullOrWhiteSpace(value.CardName)).ToArray();
            foreach (var row in CategoryWriteOrder.Observations(validRows,
                         value => cardIds[CardNormalizer.Normalize(value.CardName)], value => value.Category, _ => normalizedBoard))
            {
                var cardId = cardIds[CardNormalizer.Normalize(row.CardName)];
                var deckCountValue = row.DeckCount > 0 ? row.DeckCount : deckCount;
                await UpsertCategoryObservationAsync(connection, transaction, sourceId.Value, cardId, row.CardName,
                    row.Category, normalizedBoard, row.Count, deckCountValue, lastSeenUtc, deltas, cancellationToken);
            }

            if (validRows.Length > 0)
            {
                await SetHarvestedUtcAsync(connection, transaction, sourceId.Value, lastSeenUtc, cancellationToken);
            }

            await ApplySummaryDeltasAsync(connection, transaction, deltas, cancellationToken);
            await DeckQueueRepository.RecomputeStoredLiveRowsMarkerForSourcesAsync(connection, transaction, new[] { sourceId.Value }, _connectionInfo.IsPostgres, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }, _schema.Logger, cancellationToken);
    }

    /// <summary>
    /// Removes all cached observation and deck total rows for the provided source.
    /// </summary>
    /// <param name="source">Source label to remove.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    internal async Task DeleteSourceDataAsync(string source, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return;
        }

        await _schema.EnsureSchemaAsync(cancellationToken);
        await _schema.EnsureCardCategoryQualifiedBackfilledAsync(cancellationToken);
        await DeadlockRetry.ExecuteAsync(async () =>
        {
            await using var connection = CreateConnection();
            await connection.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            var sourceId = await ResolveSourceIdForWriteAsync(connection, transaction, source, cancellationToken);
            if (sourceId is null)
            {
                await transaction.CommitAsync(cancellationToken);
                return;
            }

            var deltas = new CategoryWriteOrder();
            await DeleteCategoryObservationsForSourceAsync(connection, transaction, sourceId.Value, deltas, cancellationToken);
            await connection.ExecuteAsync(new CommandDefinition(
                "DELETE FROM card_deck_totals WHERE source_id = @sourceId;",
                new { sourceId = sourceId.Value }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
            await ApplySummaryDeltasAsync(connection, transaction, deltas, cancellationToken);
            await DeckQueueRepository.RecomputeStoredLiveRowsMarkerForSourcesAsync(connection, transaction, new[] { sourceId.Value }, _connectionInfo.IsPostgres, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }, _schema.Logger, cancellationToken);
    }

    /// <summary>
    /// Removes stored live-deck rows and marks eligible queue rows with their skip reason.
    /// </summary>
    internal async Task<int> RemoveStoredDecksAsync(IReadOnlyList<(long DeckQueueId, string SkipReason)> removals, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(removals);
        if (removals.Count == 0)
        {
            return 0;
        }

        var reasons = new Dictionary<long, string>();
        foreach (var removal in removals)
        {
            if (removal.SkipReason is not (DeckSkipReasons.Retention or DeckSkipReasons.NotCommanderFormat or DeckSkipReasons.NoCommander or DeckSkipReasons.NotFound))
            {
                throw new ArgumentException($"Unsupported skip reason: {removal.SkipReason}", nameof(removals));
            }

            if (!reasons.TryAdd(removal.DeckQueueId, removal.SkipReason))
            {
                throw new ArgumentException($"Duplicate deck queue ID: {removal.DeckQueueId}", nameof(removals));
            }
        }

        await _schema.EnsureSchemaAsync(cancellationToken);
        await _schema.EnsureCardCategoryQualifiedBackfilledAsync(cancellationToken);
        var markedCount = 0;
        await DeadlockRetry.ExecuteAsync(async () =>
        {
            markedCount = 0;
            await using var connection = CreateConnection();
            await connection.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            var ids = reasons.Keys.ToArray();
            var membership = _connectionInfo.IsPostgres ? "= ANY(@ids)" : "IN @ids";
            var candidates = (await connection.QueryAsync<StoredDeckRemovalRow>(new CommandDefinition(
                $"SELECT q.id AS Id, q.commander_name AS CommanderName, {IntegerProjection("q.processed", "Processed", _connectionInfo.IsPostgres)}, {IntegerProjection("q.skipped", "Skipped", _connectionInfo.IsPostgres)} FROM deck_queue q WHERE q.id {membership} AND {DeckQueueRepository.StoredLiveRowsExistsSql};",
                new { ids, livePrefix = ArchidektLiveSourcePrefix, livePrefixLength = ArchidektLiveSourcePrefix.Length }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false))
                .Where(row => reasons[row.Id] switch
                {
                    DeckSkipReasons.Retention => row.Processed == 1 && row.Skipped == 0,
                    // Why: the drain holds a terminal not-found deck pending while its live rows are archived.
                    DeckSkipReasons.NotFound => true,
                    _ => !(row.Processed == 0 && row.Skipped == 0)
                })
                .OrderBy(row => row.Id)
                .ToArray();
            if (candidates.Length == 0)
            {
                await DeckQueueRepository.RecomputeStoredLiveRowsMarkerAsync(connection, transaction, ids, _connectionInfo.IsPostgres, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return;
            }

            if (_connectionInfo.IsPostgres)
            {
                foreach (var candidate in candidates.Where(row => IsRetentionPreservingReason(reasons[row.Id])))
                {
                    await connection.ExecuteAsync(new CommandDefinition(
                        "SELECT pg_advisory_xact_lock(@lockClass, @deckQueueId);",
                        new { lockClass = DeckArchiveLockClass, deckQueueId = checked((int)candidate.Id) },
                        transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
                }
            }

            if (FoldAfterArchiveLocks is not null)
            {
                await FoldAfterArchiveLocks().ConfigureAwait(false);
            }

            var candidateIds = candidates.Select(row => row.Id).ToArray();
            var sourcesByDeck = await ReadRetentionLiveSourcesAsync(connection, transaction, candidateIds, _connectionInfo.IsPostgres, cancellationToken).ConfigureAwait(false);
            // Why: under PostgreSQL READ COMMITTED this separate statement sees commits before the source lock was granted.
            var confirmedCandidates = (await connection.QueryAsync<StoredRetentionFingerprintRow>(new CommandDefinition(
                $"SELECT q.id AS Id, q.retention_core_fingerprint AS Fingerprint FROM deck_queue q WHERE q.id {membership} AND {DeckQueueRepository.StoredLiveRowsExistsSql};",
                new { ids = candidateIds, livePrefix = ArchidektLiveSourcePrefix, livePrefixLength = ArchidektLiveSourcePrefix.Length }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false))
                .ToDictionary(row => row.Id, row => row.Fingerprint);
            candidates = candidates.Where(candidate => confirmedCandidates.ContainsKey(candidate.Id)).ToArray();
            if (candidates.Length == 0)
            {
                await DeckQueueRepository.RecomputeStoredLiveRowsMarkerAsync(connection, transaction, ids, _connectionInfo.IsPostgres, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return;
            }
            var coreHashes = new Dictionary<long, string?>();
            var deltas = new CategoryWriteOrder();
            var retentionCandidates = candidates.Where(row => IsRetentionPreservingReason(reasons[row.Id])).ToArray();
            var storedCores = await ReadStoredRetentionCoresAsync(connection, transaction,
                retentionCandidates.Select(candidate => candidate.Id).ToArray(), sourcesByDeck, _connectionInfo.IsPostgres,
                cancellationToken).ConfigureAwait(false);
            foreach (var candidate in retentionCandidates)
            {
                var stored = storedCores[candidate.Id];
                // Why: only pre-T1 decks need to reconstruct the legacy fingerprint from their stored rows.
                coreHashes[candidate.Id] = confirmedCandidates[candidate.Id] ?? stored.ComputeFingerprint();
                foreach (var row in stored.Totals)
                {
                    await connection.ExecuteAsync(new CommandDefinition(
                        "INSERT INTO card_deck_totals_archive (card_id, board, deck_count) VALUES (@CardId, @Board, @DeckCount) " +
                        "ON CONFLICT(card_id, board) DO UPDATE SET deck_count = card_deck_totals_archive.deck_count + excluded.deck_count;",
                        row, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
                }
                foreach (var row in stored.Observations)
                {
                    await connection.ExecuteAsync(new CommandDefinition(
                        "INSERT INTO card_category_archive (card_id, category, board, raw_rows) VALUES (@CardId, @Category, @Board, 1) " +
                        "ON CONFLICT(card_id, category, board) DO UPDATE SET raw_rows = card_category_archive.raw_rows + 1;",
                        row, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
                }
                // Why: only observations with a matching totals grain participate in the live reader's JOIN.
                var totalKeys = stored.Totals.Select(row => (row.SourceId, row.CardId, row.Board)).ToHashSet();
                var contributions = CategoryDeckCountAggregation.Fold(stored.Observations
                    .Where(row => totalKeys.Contains((row.SourceId, row.CardId, row.Board)))
                    .Select(row => new CategoryDeckCountAggregation.LiveRow(row.SourceId, row.CardId, row.Board, row.Category, row.DeckCount)));
                foreach (var row in contributions)
                {
                    await connection.ExecuteAsync(new CommandDefinition(
                        "INSERT INTO card_category_deck_archive (card_id, canonical_category, board, included_deck_count, fallback_deck_count, included_label_rows) " +
                        "VALUES (@CardId, @CanonicalCategory, @Board, @IncludedDeckCount, @FallbackDeckCount, @IncludedLabelRows) " +
                        "ON CONFLICT(card_id, canonical_category, board) DO UPDATE SET " +
                        "included_deck_count = card_category_deck_archive.included_deck_count + excluded.included_deck_count, " +
                        "fallback_deck_count = card_category_deck_archive.fallback_deck_count + excluded.fallback_deck_count, " +
                        "included_label_rows = card_category_deck_archive.included_label_rows + excluded.included_label_rows;",
                        new { row.CardId, row.CanonicalCategory, row.Board, row.IncludedDeckCount, row.FallbackDeckCount, row.IncludedLabelRows },
                        transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
                }
                foreach (var row in stored.Observations)
                {
                    deltas.AddArchived(row.CardId, row.Category, 1);
                }
                var manifest = new DeckCategoryArchiveManifest(
                    stored.Observations.Select(row => (row.CardId, row.Category, row.Board, checked((int)row.DeckCount))).ToArray(),
                    stored.Totals.Select(row => (row.CardId, row.Board, checked((int)row.DeckCount))).ToArray(), contributions);
                await connection.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO deck_category_archive_manifest (deck_queue_id, archived_utc, format_version, payload) " +
                    "VALUES (@deckQueueId, @archivedUtc, @formatVersion, @payload);",
                    new
                    {
                        deckQueueId = candidate.Id,
                        archivedUtc = DateTimeOffset.UtcNow.ToString("O"),
                        formatVersion = DeckCategoryArchiveManifest.FormatVersion,
                        payload = manifest.Encode()
                    }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
            }

            var confirmedSourceIds = sourcesByDeck
                .Where(entry => confirmedCandidates.ContainsKey(entry.Key))
                .SelectMany(entry => entry.Value)
                .OrderBy(sourceId => sourceId);
            foreach (var sourceId in confirmedSourceIds)
            {
                await DeleteCategoryObservationsForSourceAsync(connection, transaction, sourceId, deltas, cancellationToken);
                await connection.ExecuteAsync(new CommandDefinition("DELETE FROM card_deck_totals WHERE source_id = @sourceId;", new { sourceId }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
            }

            await ApplySummaryDeltasAsync(connection, transaction, deltas, cancellationToken);
            FoldFault?.Invoke(connection, transaction);
            foreach (var candidate in candidates)
            {
                var reason = reasons[candidate.Id];
                var sql = reason switch
                {
                    DeckSkipReasons.NotFound => $"UPDATE deck_queue SET processed = 1, skipped = 1, skip_reason = {DeckQueueRepository.RetentionPreservingSkipReasonSql}, content_hash = NULL, last_checked_utc = @now, refresh_requested_utc = NULL WHERE id = @id;",
                    DeckSkipReasons.Retention => "UPDATE deck_queue SET processed = 1, skipped = 1, skip_reason = @skipReason, content_hash = NULL, retention_core_hash = @coreHash WHERE id = @id AND processed = 1 AND skipped = 0;",
                    _ => "UPDATE deck_queue SET processed = 1, skipped = 1, skip_reason = @skipReason, content_hash = NULL, retention_core_hash = @coreHash WHERE id = @id AND NOT (processed = 0 AND skipped = 0);"
                };
                var changed = await connection.ExecuteAsync(new CommandDefinition(
                    sql,
                    new { id = candidate.Id, skipReason = reason, now = DateTime.UtcNow, coreHash = reason == DeckSkipReasons.Retention ? coreHashes[candidate.Id] : null }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
                markedCount += changed;
                if (changed == 0)
                {
                    await connection.ExecuteAsync(new CommandDefinition("UPDATE deck_queue SET content_hash = NULL, retention_core_hash = NULL WHERE id = @id AND processed = 0 AND skipped = 0;", new { id = candidate.Id }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
                }
            }

            await DeckQueueRepository.RefreshCommanderSummaryAsync(connection, transaction, candidates.Select(row => row.CommanderName), _connectionInfo.IsPostgres, cancellationToken).ConfigureAwait(false);
            await DeckQueueRepository.RecomputeStoredLiveRowsMarkerAsync(connection, transaction, ids, _connectionInfo.IsPostgres, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }, _schema.Logger, cancellationToken);
        return markedCount;
    }

    private static bool IsRetentionPreservingReason(string reason) =>
        reason is DeckSkipReasons.Retention or DeckSkipReasons.NotFound;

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
    internal async Task PersistObservedCategoriesAsync(string source, string cardName, IReadOnlyList<string> categories, int quantity = 1, string board = "mainboard", int deckCountIncrement = 0, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(cardName) || categories.Count == 0 || quantity <= 0)
        {
            return;
        }

        await _schema.EnsureSchemaAsync(cancellationToken);
        await _schema.EnsureCardCategoryQualifiedBackfilledAsync(cancellationToken);
        await DeadlockRetry.ExecuteAsync(async () =>
        {
            await using var connection = CreateConnection();
            await connection.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            var sourceId = await ResolveSourceIdAsync(connection, transaction, source, cancellationToken);
            var cardIds = await ResolveCardIdsAsync(connection, transaction, new[] { cardName }, cancellationToken);
            var cardId = cardIds[CardNormalizer.Normalize(cardName)];
            var normalizedBoard = NormalizeBoard(board);
            var lastSeenUtc = DateTime.UtcNow;
            var deltas = new CategoryWriteOrder();
            foreach (var category in CategoryWriteOrder.Observations(categories, _ => cardId, value => value, _ => normalizedBoard))
            {
                await UpsertCategoryObservationAsync(connection, transaction, sourceId, cardId, cardName, category,
                    normalizedBoard, quantity, deckCountIncrement, lastSeenUtc, deltas, cancellationToken);
            }

            await SetHarvestedUtcAsync(connection, transaction, sourceId, lastSeenUtc, cancellationToken);

            await ApplySummaryDeltasAsync(connection, transaction, deltas, cancellationToken);
            await DeckQueueRepository.RecomputeStoredLiveRowsMarkerForSourcesAsync(connection, transaction, new[] { sourceId }, _connectionInfo.IsPostgres, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }, _schema.Logger, cancellationToken);
    }

    internal async Task RefreshRetentionCoreFingerprintAsync(string deckId, string contentHash, string fingerprint, CancellationToken cancellationToken)
    {
        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);
        // Why: a concurrent replacement can change the content hash after the caller reads it.
        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE deck_queue SET retention_core_fingerprint = @fingerprint
            WHERE deck_id = @deckId AND content_hash = @contentHash
                AND (retention_core_fingerprint IS NULL OR retention_core_fingerprint <> @fingerprint);
            """,
            new { deckId, contentHash, fingerprint }, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>
    /// Persists URL-import observations atomically, refusing decks already archived by retention.
    /// </summary>
    public async Task<UrlImportPersistResult> PersistUrlImportDeckAsync(string archidektDeckId, string source, IReadOnlyList<DeckEntry> entries, CancellationToken cancellationToken = default)
    {
        await _schema.EnsureSchemaAsync(cancellationToken);
        await _schema.EnsureCardCategoryQualifiedBackfilledAsync(cancellationToken);
        var result = new UrlImportPersistResult(false);
        await DeadlockRetry.ExecuteAsync(async () =>
        {
            await using var connection = CreateConnection();
            await connection.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            var deckQueueId = await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
                "SELECT id FROM deck_queue WHERE deck_id = @archidektDeckId;",
                new { archidektDeckId }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
            if (deckQueueId is not null)
            {
                await LockArchiveAsync(connection, transaction, deckQueueId.Value, cancellationToken);
                var archived = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                    "SELECT COUNT(*) FROM deck_category_archive_manifest WHERE deck_queue_id = @deckQueueId;",
                    new { deckQueueId }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
                if (archived != 0)
                {
                    result = new UrlImportPersistResult(true);
                    return;
                }
            }

            if (UrlImportBeforeWrite is not null)
            {
                await UrlImportBeforeWrite().ConfigureAwait(false);
            }

            if (!string.IsNullOrWhiteSpace(source))
            {
                var observations = DeckCategoryCacheWriter.BuildCanonicalBatch(entries).Observations
                    .Where(item => !string.IsNullOrWhiteSpace(item.CardName) && item.Quantity > 0)
                    .ToArray();
                // Why: lock the independent URL source for replacement without invoking unarchive.
                var sourceId = observations.Length > 0
                    ? await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
                        "INSERT INTO sources (source) VALUES (@source) ON CONFLICT(source) DO UPDATE SET source = excluded.source RETURNING id;",
                        new { source }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false)
                    : await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
                        "SELECT id FROM sources WHERE source = @source" + (_connectionInfo.IsPostgres ? " FOR UPDATE;" : ";"),
                        new { source }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
                if (sourceId is long id)
                {
                    var deltas = new CategoryWriteOrder();
                    await DeleteCategoryObservationsForSourceAsync(connection, transaction, id, deltas, cancellationToken);
                    var cardIds = await ResolveCardIdsAsync(connection, transaction, observations.Select(item => item.CardName), cancellationToken);
                    var lastSeenUtc = DateTime.UtcNow;
                    foreach (var item in observations.OrderBy(item => cardIds[CardNormalizer.Normalize(item.CardName)])
                                 .ThenBy(item => item.Category, StringComparer.Ordinal)
                                 .ThenBy(item => item.Board, StringComparer.Ordinal))
                    {
                        await UpsertCategoryObservationAsync(connection, transaction, id,
                            cardIds[CardNormalizer.Normalize(item.CardName)], item.CardName, item.Category,
                            item.Board, item.Quantity, item.DeckCountIncrement, lastSeenUtc, deltas, cancellationToken);
                    }

                    if (observations.Length > 0)
                    {
                        await SetHarvestedUtcAsync(connection, transaction, id, lastSeenUtc, cancellationToken);
                    }

                    await ApplySummaryDeltasAsync(connection, transaction, deltas, cancellationToken);
                    await DeckQueueRepository.RecomputeStoredLiveRowsMarkerForSourcesAsync(connection, transaction, new[] { id }, _connectionInfo.IsPostgres, cancellationToken);
                }
            }
            await transaction.CommitAsync(cancellationToken);
        }, _schema.Logger, cancellationToken);
        return result;
    }

    /// <summary>
    /// Persists the number of decks that contain the given card on the specified board.
    /// </summary>
    internal async Task PersistCardDeckTotalsAsync(string source, string cardName, string board = "mainboard", int deckCountIncrement = 1, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(cardName) || deckCountIncrement <= 0)
        {
            return;
        }

        await _schema.EnsureSchemaAsync(cancellationToken);
        await _schema.EnsureCardCategoryQualifiedBackfilledAsync(cancellationToken);
        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var sourceId = await ResolveSourceIdAsync(connection, transaction, source, cancellationToken);
        var cardIds = new Dictionary<string, long>(StringComparer.Ordinal);
        var cardId = await ResolveCardIdAsync(connection, transaction, cardName, cardIds, cancellationToken);
        var lastSeenUtc = DateTime.UtcNow;
        await UpsertCardDeckTotalAsync(
            connection,
            transaction,
            sourceId,
            cardId,
            NormalizeBoard(board),
            deckCountIncrement,
            lastSeenUtc,
            cancellationToken);
        await SetHarvestedUtcAsync(connection, transaction, sourceId, lastSeenUtc, cancellationToken);

        await DeckQueueRepository.RecomputeStoredLiveRowsMarkerForSourcesAsync(connection, transaction, new[] { sourceId }, _connectionInfo.IsPostgres, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Persists a batch of card-category observations and card-board totals in a single transaction.
    /// </summary>
    internal async Task PersistDeckCategoryBatchAsync(
        string source,
        IReadOnlyList<(string CardName, string Category, string Board, int Quantity, int DeckCountIncrement)> observations,
        IReadOnlyList<(string CardName, string Board)> cardBoardTotals,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(source) || (observations.Count == 0 && cardBoardTotals.Count == 0))
        {
            return;
        }

        await _schema.EnsureSchemaAsync(cancellationToken);
        await _schema.EnsureCardCategoryQualifiedBackfilledAsync(cancellationToken);
        await DeadlockRetry.ExecuteAsync(async () =>
        {
            await using var connection = CreateConnection();
            await connection.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            var sourceId = await ResolveSourceIdAsync(connection, transaction, source, cancellationToken);
            var validObservations = observations.Where(row => !string.IsNullOrWhiteSpace(row.CardName) && row.Quantity > 0).ToArray();
            var validTotals = cardBoardTotals.Where(row => !string.IsNullOrWhiteSpace(row.CardName)).ToArray();
            var cardIds = await ResolveCardIdsAsync(connection, transaction,
                validObservations.Select(row => row.CardName).Concat(validTotals.Select(row => row.CardName)), cancellationToken);
            var lastSeenUtc = DateTime.UtcNow;
            var deltas = new CategoryWriteOrder();
            foreach (var observation in CategoryWriteOrder.Observations(validObservations,
                         row => cardIds[CardNormalizer.Normalize(row.CardName)], row => row.Category, row => NormalizeBoard(row.Board)))
            {
                var cardId = cardIds[CardNormalizer.Normalize(observation.CardName)];
                await UpsertCategoryObservationAsync(connection, transaction, sourceId, cardId, observation.CardName,
                    observation.Category, NormalizeBoard(observation.Board), observation.Quantity,
                    observation.DeckCountIncrement, lastSeenUtc, deltas, cancellationToken);
            }

            foreach (var total in validTotals.OrderBy(row => cardIds[CardNormalizer.Normalize(row.CardName)])
                         .ThenBy(row => NormalizeBoard(row.Board), StringComparer.Ordinal))
            {
                await UpsertCardDeckTotalAsync(connection, transaction, sourceId,
                    cardIds[CardNormalizer.Normalize(total.CardName)], NormalizeBoard(total.Board), 1, lastSeenUtc, cancellationToken);
            }

            if (validObservations.Length > 0 || validTotals.Length > 0)
            {
                await SetHarvestedUtcAsync(connection, transaction, sourceId, lastSeenUtc, cancellationToken);
            }

            await ApplySummaryDeltasAsync(connection, transaction, deltas, cancellationToken);
            await DeckQueueRepository.RecomputeStoredLiveRowsMarkerForSourcesAsync(connection, transaction, new[] { sourceId }, _connectionInfo.IsPostgres, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }, _schema.Logger, cancellationToken);
    }

    /// <summary>Replaces one deck's categories and its hash in one transaction (spec 4.8).</summary>
    internal async Task ReplaceDeckCategoryBatchAsync(
        string source,
        IReadOnlyList<(string CardName, string Category, string Board, int Quantity, int DeckCountIncrement)> observations,
        IReadOnlyList<(string CardName, string Board)> cardBoardTotals,
        DeckContentHashWrite? contentHashWrite,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        await _schema.EnsureSchemaAsync(cancellationToken);
        await _schema.EnsureCardCategoryQualifiedBackfilledAsync(cancellationToken);
        await DeadlockRetry.ExecuteAsync(async () =>
        {
            await using var connection = CreateConnection();
            await connection.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            var validObservations = observations.Where(row => !string.IsNullOrWhiteSpace(row.CardName) && row.Quantity > 0).ToArray();
            var validTotals = cardBoardTotals.Where(row => !string.IsNullOrWhiteSpace(row.CardName)).ToArray();
            if (validObservations.Length == 0 && validTotals.Length == 0)
            {
                var deckQueueId = await ResolveDeckQueueIdForSourceAsync(connection, transaction, source, cancellationToken);
                if (deckQueueId is not null)
                {
                    await LockArchiveAsync(connection, transaction, deckQueueId.Value, cancellationToken);
                    await UnarchiveDeckAsync(connection, transaction, deckQueueId.Value, cancellationToken);
                }
            }
            var sourceId = validObservations.Length == 0 && validTotals.Length == 0
                ? await ResolveSourceIdForWriteAsync(connection, transaction, source, cancellationToken)
                : await ResolveSourceIdAsync(connection, transaction, source, cancellationToken);
            var deltas = new CategoryWriteOrder();
            if (sourceId is not null)
            {
                var cardIds = await ResolveCardIdsAsync(connection, transaction,
                    validObservations.Select(row => row.CardName).Concat(validTotals.Select(row => row.CardName)), cancellationToken);
                await DeleteCategoryObservationsForSourceAsync(connection, transaction, sourceId.Value, deltas, cancellationToken);
                await connection.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM card_deck_totals WHERE source_id = @sourceId;",
                    new { sourceId = sourceId.Value }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
                var lastSeenUtc = DateTime.UtcNow;
                foreach (var observation in CategoryWriteOrder.Observations(validObservations,
                             row => cardIds[CardNormalizer.Normalize(row.CardName)], row => row.Category, row => NormalizeBoard(row.Board)))
                {
                    await UpsertCategoryObservationAsync(connection, transaction, sourceId.Value,
                        cardIds[CardNormalizer.Normalize(observation.CardName)], observation.CardName, observation.Category,
                        NormalizeBoard(observation.Board), observation.Quantity, observation.DeckCountIncrement, lastSeenUtc, deltas, cancellationToken);
                }

                foreach (var total in validTotals.OrderBy(row => cardIds[CardNormalizer.Normalize(row.CardName)])
                             .ThenBy(row => NormalizeBoard(row.Board), StringComparer.Ordinal))
                {
                    await UpsertCardDeckTotalAsync(connection, transaction, sourceId.Value,
                        cardIds[CardNormalizer.Normalize(total.CardName)], NormalizeBoard(total.Board), 1, lastSeenUtc, cancellationToken);
                }

                if (validObservations.Length > 0 || validTotals.Length > 0)
                {
                    await SetHarvestedUtcAsync(connection, transaction, sourceId.Value, lastSeenUtc, cancellationToken);
                }

                await ApplySummaryDeltasAsync(connection, transaction, deltas, cancellationToken);
            }

            if (contentHashWrite is not null)
            {
                await UpdateDeckContentHashAsync(connection, transaction, contentHashWrite, cancellationToken).ConfigureAwait(false);
            }

            if (sourceId is not null)
            {
                await DeckQueueRepository.RecomputeStoredLiveRowsMarkerForSourcesAsync(connection, transaction, new[] { sourceId.Value }, _connectionInfo.IsPostgres, cancellationToken);
            }
            await transaction.CommitAsync(cancellationToken);
        }, _schema.Logger, cancellationToken);
    }

    internal async Task<IReadOnlyList<string>> GetSourceLabelsByPrefixAsync(string prefix, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        await _schema.EnsureSchemaAsync(cancellationToken);
        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);
        var pattern = prefix.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
        var rows = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT source FROM sources WHERE source LIKE @pattern ESCAPE '\\';",
            new { pattern }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.ToArray();
    }

    internal async Task RemoveDeckSourcesAsync(IReadOnlyList<string> sources, DeckContentHashWrite contentHashWrite, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sources);
        await _schema.EnsureSchemaAsync(cancellationToken);
        await _schema.EnsureCardCategoryQualifiedBackfilledAsync(cancellationToken);
        await DeadlockRetry.ExecuteAsync(async () =>
        {
            await using var connection = CreateConnection();
            await connection.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            var deckQueueId = await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
                "SELECT id FROM deck_queue WHERE deck_id = @deckId;",
                new { deckId = contentHashWrite.DeckId }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
            if (deckQueueId is not null)
            {
                await LockArchiveAsync(connection, transaction, deckQueueId.Value, cancellationToken);
                await UnarchiveDeckAsync(connection, transaction, deckQueueId.Value, cancellationToken);
            }
            var deltas = new CategoryWriteOrder();
            var sourceIds = new List<long>();
            foreach (var source in sources.Where(source => !string.IsNullOrWhiteSpace(source)).Distinct(StringComparer.Ordinal))
            {
                var sourceId = await ResolveSourceIdForWriteAsync(connection, transaction, source, cancellationToken);
                if (sourceId is null)
                {
                    continue;
                }

                await DeleteCategoryObservationsForSourceAsync(connection, transaction, sourceId.Value, deltas, cancellationToken);
                await connection.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM card_deck_totals WHERE source_id = @sourceId;",
                    new { sourceId = sourceId.Value }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
                sourceIds.Add(sourceId.Value);
            }

            await ApplySummaryDeltasAsync(connection, transaction, deltas, cancellationToken);
            await UpdateDeckContentHashAsync(connection, transaction, contentHashWrite, cancellationToken).ConfigureAwait(false);
            await DeckQueueRepository.RecomputeStoredLiveRowsMarkerForSourcesAsync(connection, transaction, sourceIds, _connectionInfo.IsPostgres, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }, _schema.Logger, cancellationToken);
    }

    private const string UpdateDeckContentHashSql =
        "UPDATE deck_queue SET content_hash = @hash, retention_core_fingerprint = @fingerprint WHERE deck_id = @deckId;";

    private static Task UpdateDeckContentHashAsync(
        DbConnection connection, DbTransaction transaction, DeckContentHashWrite contentHashWrite, CancellationToken cancellationToken)
        => connection.ExecuteAsync(new CommandDefinition(
            UpdateDeckContentHashSql,
            new { deckId = contentHashWrite.DeckId, hash = contentHashWrite.Hash, fingerprint = contentHashWrite.RetentionCoreFingerprint },
            transaction: transaction, cancellationToken: cancellationToken));

    /// <summary>
    /// Retrieves deck totals for the card, optionally filtered by board.
    /// Published PostgreSQL totals reflect the last completed board-role rebuild.
    /// </summary>
    internal async Task<CardDeckTotals> GetCardDeckTotalsAsync(string cardName, string? boardFilter = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardName);
        await _schema.EnsureSchemaAsync(cancellationToken);

        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);

        var normalized = CardNormalizer.Normalize(cardName);
        if (_connectionInfo.IsPostgres)
        {
            var published = await ReadPublishedCardDeckTotalsAsync(connection, normalized, boardFilter, cancellationToken);
            if (published is not null)
            {
                return published;
            }
        }

        // Why: a new card or a database without a published generation still needs live totals.
        return await ReadLiveCardDeckTotalsAsync(connection, normalized, boardFilter, cancellationToken);
    }

    internal async Task<CardDeckTotals> GetLiveCardDeckTotalsForTestsAsync(
        string cardName, string? boardFilter = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cardName);
        await _schema.EnsureSchemaAsync(cancellationToken);

        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);
        return await ReadLiveCardDeckTotalsAsync(connection, CardNormalizer.Normalize(cardName), boardFilter, cancellationToken);
    }

    private static async Task<CardDeckTotals> ReadLiveCardDeckTotalsAsync(
        DbConnection connection, string normalized, string? boardFilter, CancellationToken cancellationToken)
    {
        var filterClause = boardFilter is null ? string.Empty : "AND t.board = @board";
        var rows = await connection.QueryAsync<BoardDeckTotalRow>(new CommandDefinition(
            $"""
            SELECT t.board, SUM(t.deck_count) AS total
            FROM (
                SELECT card_id, board, deck_count FROM card_deck_totals
                UNION ALL
                SELECT card_id, board, deck_count FROM card_deck_totals_archive
            ) t
            JOIN cards c ON c.id = t.card_id
            WHERE c.normalized_card_name = @normalized
            {filterClause}
            GROUP BY t.board;
            """,
            new
            {
                normalized,
                board = boardFilter is null ? null : NormalizeBoard(boardFilter)
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        return BuildCardDeckTotals(rows);
    }

    private static CardDeckTotals BuildCardDeckTotals(IEnumerable<BoardDeckTotalRow> rows)
    {
        var boardCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            boardCounts[row.Board] = checked((int)row.Total);
        }

        var totalDecks = boardCounts.Values.Sum();
        return new CardDeckTotals(totalDecks, boardCounts);
    }

    /// <summary>
    /// Checks whether the repository already contains entries for the source.
    /// </summary>
    /// <param name="source">Source label to check.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    internal async Task<bool> HasSourceDataAsync(string source, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return false;
        }

        await _schema.EnsureSchemaAsync(cancellationToken);
        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);

        var sourceId = await ResolveSourceIdForReadAsync(connection, null, source, cancellationToken);
        if (sourceId is null)
        {
            return false;
        }

        var result = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            "SELECT COUNT(1) FROM card_category_observations WHERE source_id = @sourceId;",
            new { sourceId = sourceId.Value },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return result > 0L;
    }

    private static async Task<long> ResolveCardIdAsync(
        DbConnection connection,
        DbTransaction transaction,
        string cardName,
        IDictionary<string, long> cache,
        CancellationToken cancellationToken)
    {
        var normalized = CardNormalizer.Normalize(cardName);
        if (cache.TryGetValue(normalized, out var cachedId))
        {
            return cachedId;
        }

        var id = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            """
            INSERT INTO cards (normalized_card_name, display_name)
            VALUES (@normalized, @display)
            ON CONFLICT(normalized_card_name)
            DO UPDATE SET display_name = excluded.display_name
            RETURNING id;
            """,
            new { normalized, display = cardName },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        cache[normalized] = id;
        return id;
    }

    private static async Task<Dictionary<string, long>> ResolveCardIdsAsync(
        DbConnection connection, DbTransaction transaction, IEnumerable<string> names, CancellationToken cancellationToken)
    {
        var ids = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var name in CategoryWriteOrder.CardNames(names))
        {
            await ResolveCardIdAsync(connection, transaction, name, ids, cancellationToken);
        }

        return ids;
    }

    private async Task LockArchiveAsync(DbConnection connection, DbTransaction transaction, long deckQueueId, CancellationToken cancellationToken)
    {
        if (_connectionInfo.IsPostgres)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                "SELECT pg_advisory_xact_lock(@lockClass, @deckQueueId);",
                new { lockClass = DeckArchiveLockClass, deckQueueId = checked((int)deckQueueId) },
                transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        }
    }

    private async Task<bool> UnarchiveDeckAsync(DbConnection connection, DbTransaction transaction, long deckQueueId, CancellationToken cancellationToken)
    {
        var stored = await connection.QuerySingleOrDefaultAsync<ArchiveManifestRow>(new CommandDefinition(
            "SELECT format_version AS FormatVersion, payload AS Payload FROM deck_category_archive_manifest WHERE deck_queue_id = @deckQueueId;",
            new { deckQueueId }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        if (stored is null)
        {
            return false;
        }
        var manifest = DeckCategoryArchiveManifest.Decode(stored.FormatVersion, stored.Payload);
        var deltas = new CategoryWriteOrder();
        await ArchiveManifestSubtraction.SubtractAsync(
            manifest,
            deckQueueId,
            (sql, parameters) => connection.ExecuteAsync(new CommandDefinition(
                sql, parameters, transaction: transaction, cancellationToken: cancellationToken)),
            guard: false,
            afterTotals: () => UnarchiveFault?.Invoke()).ConfigureAwait(false);
        foreach (var row in manifest.Observations)
        {
            deltas.AddArchived(row.CardId, row.Category, -1);
        }
        await ApplySummaryDeltasAsync(connection, transaction, deltas, cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM deck_category_archive_manifest WHERE deck_queue_id = @deckQueueId;",
            new { deckQueueId }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return true;
    }

    private sealed class ArchiveManifestRow
    {
        public int FormatVersion { get; init; }

        public byte[] Payload { get; init; } = [];
    }

    internal async Task RemoveArchivedDecksAsync(IReadOnlyList<(long DeckQueueId, string SkipReason)> decks, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(decks);
        var ids = new HashSet<long>();
        foreach (var deck in decks)
        {
            if (deck.SkipReason is not (DeckSkipReasons.NotCommanderFormat or DeckSkipReasons.NoCommander))
                throw new ArgumentException($"Unsupported skip reason: {deck.SkipReason}", nameof(decks));
            if (!ids.Add(deck.DeckQueueId))
                throw new ArgumentException($"Duplicate deck queue ID: {deck.DeckQueueId}", nameof(decks));
        }
        if (decks.Count == 0)
        {
            return;
        }
        await _schema.EnsureSchemaAsync(cancellationToken);
        await _schema.EnsureCardCategoryQualifiedBackfilledAsync(cancellationToken);
        await DeadlockRetry.ExecuteAsync(async () =>
        {
            await using var connection = CreateConnection();
            await connection.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            var ordered = decks.OrderBy(row => row.DeckQueueId).ToArray();
            foreach (var deck in ordered)
            {
                await LockArchiveAsync(connection, transaction, deck.DeckQueueId, cancellationToken);
            }
            var commanders = new List<string>();
            foreach (var deck in ordered)
            {
                if (!await UnarchiveDeckAsync(connection, transaction, deck.DeckQueueId, cancellationToken))
                {
                    continue;
                }
                var commander = await connection.ExecuteScalarAsync<string?>(new CommandDefinition(
                    "SELECT commander_name FROM deck_queue WHERE id = @id;",
                    new { id = deck.DeckQueueId }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
                if (commander is not null)
                {
                    commanders.Add(commander);
                }
                var changed = await connection.ExecuteAsync(new CommandDefinition(
                    "UPDATE deck_queue SET processed = 1, skipped = 1, skip_reason = @reason, content_hash = NULL, retention_core_hash = NULL " +
                    "WHERE id = @id AND NOT (processed = 0 AND skipped = 0);",
                    new { id = deck.DeckQueueId, reason = deck.SkipReason }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
                if (changed == 0)
                {
                    await connection.ExecuteAsync(new CommandDefinition(
                        "UPDATE deck_queue SET content_hash = NULL, retention_core_hash = NULL WHERE id = @id AND processed = 0 AND skipped = 0;",
                        new { id = deck.DeckQueueId }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
                }
            }
            await DeckQueueRepository.RefreshCommanderSummaryAsync(connection, transaction, commanders, _connectionInfo.IsPostgres, cancellationToken).ConfigureAwait(false);
            await DeckQueueRepository.RecomputeStoredLiveRowsMarkerAsync(connection, transaction, ordered.Select(row => row.DeckQueueId).ToArray(), _connectionInfo.IsPostgres, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }, _schema.Logger, cancellationToken);
    }

    private async Task<long?> ResolveSourceIdForWriteAsync(
        DbConnection connection, DbTransaction transaction, string source, CancellationToken cancellationToken)
    {
        var sql = _connectionInfo.Provider == RelationalDatabaseProvider.Postgres
            ? "SELECT id FROM sources WHERE source = @source FOR UPDATE;"
            : "SELECT id FROM sources WHERE source = @source;";
        return await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
            sql, new { source }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private static Task SetHarvestedUtcAsync(DbConnection connection, DbTransaction transaction, long sourceId,
        DateTime harvestedUtc, CancellationToken cancellationToken)
        => connection.ExecuteAsync(new CommandDefinition(
            "UPDATE sources SET harvested_utc = @harvestedUtc WHERE id = @sourceId;",
            new { sourceId, harvestedUtc }, transaction: transaction, cancellationToken: cancellationToken));

    internal async Task<(long? LastSourceId, int SourcesUpdated)> BackfillSourceHarvestedUtcBatchAsync(
        long afterSourceId, int batchSize, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
        await _schema.EnsureSchemaAsync(cancellationToken);
        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken);

        // Keep the expanded parameter list within SQLite's limits.
        var sourceIds = (await connection.QueryAsync<long>(new CommandDefinition(
            """
            SELECT id FROM sources
            WHERE id > @afterSourceId AND harvested_utc IS NULL
            ORDER BY id
            LIMIT @limit;
            """,
            new { afterSourceId, limit = Math.Min(batchSize, 500) }, cancellationToken: cancellationToken))).ToArray();
        if (sourceIds.Length == 0)
        {
            return (null, 0);
        }

        // Why: Fixed-width UTC text lets SQLite compare legacy timestamps at full precision.
        var timestamp = _connectionInfo.IsPostgres
            ? "CAST(last_seen_utc AS TIMESTAMPTZ)"
            : """
              substr(replace(replace(replace(last_seen_utc, ' ', 'T'), '+00:00', ''), 'Z', '')
                     || CASE WHEN instr(last_seen_utc, '.') = 0 THEN '.0000000' ELSE '0000000' END,
                     1, 27) || 'Z'
              """;
        // Recheck NULL in the update so a concurrent writer's timestamp wins.
        var updated = await connection.ExecuteAsync(new CommandDefinition(
            $"""
            UPDATE sources
            SET harvested_utc = (
                SELECT MAX(fact_timestamp)
                FROM (
                    SELECT MAX({timestamp}) AS fact_timestamp
                    FROM card_category_observations WHERE source_id = sources.id
                    UNION ALL
                    SELECT MAX({timestamp}) AS fact_timestamp
                    FROM card_deck_totals WHERE source_id = sources.id
                ) AS fact_timestamps
            )
            WHERE id {(_connectionInfo.IsPostgres ? "= ANY(@sourceIds)" : "IN @sourceIds")} AND harvested_utc IS NULL
              AND (EXISTS (SELECT 1 FROM card_category_observations WHERE source_id = sources.id)
                   OR EXISTS (SELECT 1 FROM card_deck_totals WHERE source_id = sources.id));
            """,
            new { sourceIds }, cancellationToken: cancellationToken));
        return (sourceIds[^1], updated);
    }

    private static async Task<long?> ResolveSourceIdForReadAsync(
        DbConnection connection,
        DbTransaction? transaction,
        string source,
        CancellationToken cancellationToken)
    {
        return await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
            "SELECT id FROM sources WHERE source = @source;",
            new { source },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private async Task<long> ResolveSourceIdAsync(
        DbConnection connection,
        DbTransaction transaction,
        string source,
        CancellationToken cancellationToken)
    {
        var deckQueueId = await ResolveDeckQueueIdForSourceAsync(connection, transaction, source, cancellationToken);
        if (deckQueueId is not null)
        {
            await LockArchiveAsync(connection, transaction, deckQueueId.Value, cancellationToken);
            await UnarchiveDeckAsync(connection, transaction, deckQueueId.Value, cancellationToken);
        }
        return await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            """
            INSERT INTO sources (source, deck_queue_id)
            VALUES (@source, @deckQueueId)
            ON CONFLICT(source)
            DO UPDATE SET deck_queue_id = COALESCE(sources.deck_queue_id, excluded.deck_queue_id)
            RETURNING id;
            """,
            new { source, deckQueueId },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private static async Task<long?> ResolveDeckQueueIdForSourceAsync(
        DbConnection connection,
        DbTransaction transaction,
        string source,
        CancellationToken cancellationToken)
    {
        if (!source.StartsWith(ArchidektLiveSourcePrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var deckId = source[ArchidektLiveSourcePrefix.Length..];
        if (string.IsNullOrWhiteSpace(deckId))
        {
            return null;
        }

        return await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
            "SELECT id FROM deck_queue WHERE deck_id = @deckId;",
            new { deckId },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private static async Task UpsertCategoryObservationAsync(
        DbConnection connection,
        DbTransaction transaction,
        long sourceId,
        long cardId,
        string cardName,
        string category,
        string board,
        int quantity,
        int deckCountIncrement,
        DateTime lastSeenUtc,
        CategoryWriteOrder deltas,
        CancellationToken cancellationToken)
    {
        // Why: SQLite changes() also reports a conflict update, while Postgres xmax is dialect-specific.
        // RETURNING identifies new rows uniformly so only they increment the row-count summary.
        var insertedCardId = await connection.QuerySingleOrDefaultAsync<long?>(new CommandDefinition(
            """
            INSERT INTO card_category_observations (source_id, card_id, card_name, category, board, deck_count, count, last_seen_utc)
            VALUES (@sourceId, @cardId, @cardName, @category, @board, @deckCount, @quantity, @lastSeenUtc)
            ON CONFLICT(source_id, card_id, category, board)
            DO NOTHING
            RETURNING card_id;
            """,
            new
            {
                sourceId,
                cardId,
                cardName,
                category,
                board,
                deckCount = deckCountIncrement,
                quantity,
                lastSeenUtc
            },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        if (insertedCardId is not null)
        {
            deltas.Add(cardId, category, 1);
            return;
        }

        await connection.ExecuteAsync(new CommandDefinition(
            """
            UPDATE card_category_observations
            SET count = count + @quantity,
                deck_count = deck_count + @deckCount,
                card_name = @cardName,
                last_seen_utc = @lastSeenUtc
            WHERE source_id = @sourceId AND card_id = @cardId AND category = @category AND board = @board;
            """,
            new { sourceId, cardId, cardName, category, board, deckCount = deckCountIncrement, quantity, lastSeenUtc },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private async Task DeleteCategoryObservationsForSourceAsync(
        DbConnection connection, DbTransaction transaction, long sourceId, CategoryWriteOrder deltas, CancellationToken cancellationToken)
    {
        if (_connectionInfo.Provider == RelationalDatabaseProvider.Postgres)
        {
            await connection.QueryAsync<CategoryObservationKey>(new CommandDefinition(
                "SELECT card_id AS CardId, category AS Category, board AS Board FROM card_category_observations WHERE source_id = @sourceId ORDER BY card_id, category, board FOR UPDATE;",
                new { sourceId }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        }

        var deleted = await connection.QueryAsync<CategoryObservationKey>(new CommandDefinition(
            "DELETE FROM card_category_observations WHERE source_id = @sourceId RETURNING card_id AS CardId, category AS Category, board AS Board;",
            new { sourceId }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        foreach (var row in deleted)
        {
            deltas.Add(row.CardId, row.Category, -1);
        }
    }

    private static async Task ApplySummaryDeltasAsync(
        DbConnection connection, DbTransaction transaction, CategoryWriteOrder deltas, CancellationToken cancellationToken)
    {
        foreach (var (cardId, category, delta, archivedDelta) in deltas.SummaryDeltas())
        {
            await connection.ExecuteAsync(new CommandDefinition(
                "INSERT INTO card_category_summary (card_id, category, observation_rows, archived_rows) VALUES (@cardId, @category, @delta, @archivedDelta) " +
                "ON CONFLICT(card_id, category) DO UPDATE SET observation_rows = card_category_summary.observation_rows + @delta, " +
                "archived_rows = card_category_summary.archived_rows + @archivedDelta;",
                new { cardId, category, delta, archivedDelta }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
            await connection.ExecuteAsync(new CommandDefinition(
                "DELETE FROM card_category_summary WHERE card_id = @cardId AND category = @category AND observation_rows + archived_rows <= 0;",
                new { cardId, category }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
            await ApplyQualifiedSummaryRowAsync(connection, transaction, cardId, category, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task ApplyQualifiedSummaryRowAsync(
        DbConnection connection,
        DbTransaction transaction,
        long cardId,
        string category,
        CancellationToken cancellationToken)
    {
        await connection.ExecuteAsync(new CommandDefinition(
            "INSERT INTO card_category_qualified (card_id, category, observation_rows, archived_rows) " +
            "SELECT card_id, category, observation_rows, archived_rows FROM card_category_summary " +
            "WHERE card_id = @cardId AND category = @category AND observation_rows + archived_rows >= @minRows " +
            "ON CONFLICT(card_id, category) DO UPDATE SET observation_rows = excluded.observation_rows, archived_rows = excluded.archived_rows;",
            new { cardId, category, minRows = CategoryCacheSchema.DefaultMinObservationRows }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        await connection.ExecuteAsync(new CommandDefinition(
            "DELETE FROM card_category_qualified WHERE card_id = @cardId AND category = @category AND NOT EXISTS " +
            "(SELECT 1 FROM card_category_summary WHERE card_id = @cardId AND category = @category AND observation_rows + archived_rows >= @minRows);",
            new { cardId, category, minRows = CategoryCacheSchema.DefaultMinObservationRows }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private static async Task UpsertCardDeckTotalAsync(
        DbConnection connection,
        DbTransaction transaction,
        long sourceId,
        long cardId,
        string board,
        int deckCountIncrement,
        DateTime lastSeenUtc,
        CancellationToken cancellationToken)
    {
        await connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO card_deck_totals (source_id, card_id, board, deck_count, last_seen_utc)
            VALUES (@sourceId, @cardId, @board, @deckCount, @lastSeenUtc)
            ON CONFLICT(source_id, card_id, board)
            DO UPDATE SET
                deck_count = card_deck_totals.deck_count + excluded.deck_count,
                last_seen_utc = excluded.last_seen_utc;
            """,
            new
            {
                sourceId,
                cardId,
                board,
                deckCount = deckCountIncrement,
                lastSeenUtc
            },
            transaction: transaction,
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private static string NormalizeBoard(string? board)
    {
        if (string.IsNullOrWhiteSpace(board))
        {
            return "mainboard";
        }

        return board.Trim().ToLowerInvariant();
    }

    private static IReadOnlyList<CategoryKnowledgeRow> FilterGenericCategoryRowsWithFallback(IReadOnlyList<CategoryKnowledgeRow> rows)
        => FilterGenericByCardWithFallback(rows, row => row.CardName, row => row.Category);

    internal static IReadOnlyList<CategoryDeckMembership> FilterGenericMembershipWithFallback(IReadOnlyList<CategoryDeckMembership> memberships)
        => FilterGenericByCardWithFallback(memberships, membership => membership.CardName, membership => membership.Category);

    // Drops each card's generic categories when a more specific one is present, keeping
    // a fallback when only generics exist. Shared by the aggregate-row and per-deck
    // membership queries so both apply identical filtering. Distinct guards against the
    // membership query's duplicate (card, category) pairs across decks; it is a no-op for
    // the already-unique aggregate rows.
    private static IReadOnlyList<T> FilterGenericByCardWithFallback<T>(IReadOnlyList<T> items, Func<T, string> cardName, Func<T, string> category)
    {
        var categoriesByCard = items
            .GroupBy(cardName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => CategoryFilter.IncludedOrFallback(group.Select(category).Distinct(StringComparer.OrdinalIgnoreCase)),
                StringComparer.OrdinalIgnoreCase);

        return items
            .Where(item => categoriesByCard[cardName(item)].Contains(category(item), StringComparer.OrdinalIgnoreCase))
            .ToList();
    }

    private static string BuildCategoryPairKey(string categoryA, string categoryB)
    {
        return string.Compare(categoryA, categoryB, StringComparison.OrdinalIgnoreCase) <= 0
            ? string.Concat(categoryA, "|", categoryB)
            : string.Concat(categoryB, "|", categoryA);
    }

    internal static async Task<Dictionary<long, long[]>> ReadRetentionLiveSourcesAsync(
        DbConnection connection, DbTransaction transaction, long[] candidateIds, bool isPostgres, CancellationToken cancellationToken)
    {
        var membership = isPostgres ? "= ANY(@ids)" : "IN @ids";
        var sourceRows = await connection.QueryAsync<StoredLiveSourceRow>(new CommandDefinition(
            $"SELECT s.id AS SourceId, {IntegerProjection("s.deck_queue_id", "DeckQueueId", isPostgres)} FROM sources s WHERE s.deck_queue_id {membership} AND SUBSTR(s.source, 1, @livePrefixLength) = @livePrefix ORDER BY s.id" + (isPostgres ? " FOR UPDATE;" : ";"),
            new { ids = candidateIds, livePrefix = ArchidektLiveSourcePrefix, livePrefixLength = ArchidektLiveSourcePrefix.Length }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return sourceRows.GroupBy(row => row.DeckQueueId).ToDictionary(group => group.Key, group => group.Select(row => row.SourceId).ToArray());
    }

    internal static async Task<StoredRetentionCore> ReadStoredRetentionCoreAsync(
        DbConnection connection, DbTransaction transaction, long deckQueueId, long[] sourceIds, bool isPostgres, CancellationToken cancellationToken)
    {
        var sourceId = GetRetentionSourceId(deckQueueId, sourceIds);
        var rows = await ReadStoredRetentionCoreRowsAsync(connection, transaction, sourceIds, isPostgres, cancellationToken).ConfigureAwait(false);
        return rows.ForSource(sourceId);
    }

    /// <summary>Reads the stored retention core for each deck in a batch, including decks whose source has no facts.</summary>
    internal static async Task<IReadOnlyDictionary<long, StoredRetentionCore>> ReadStoredRetentionCoresAsync(
        DbConnection connection, DbTransaction transaction, IReadOnlyList<long> deckQueueIds,
        IReadOnlyDictionary<long, long[]> sourcesByDeck, bool isPostgres, CancellationToken cancellationToken)
    {
        if (deckQueueIds.Count == 0)
        {
            return new Dictionary<long, StoredRetentionCore>();
        }

        var sourceByDeck = deckQueueIds.ToDictionary(deckId => deckId,
            deckId => GetRetentionSourceId(deckId, sourcesByDeck.GetValueOrDefault(deckId) ?? []));
        var rows = await ReadStoredRetentionCoreRowsAsync(connection, transaction, sourceByDeck.Values.ToArray(), isPostgres,
            cancellationToken).ConfigureAwait(false);
        return sourceByDeck.ToDictionary(pair => pair.Key, pair => rows.ForSource(pair.Value));
    }

    private static long GetRetentionSourceId(long deckQueueId, long[] sourceIds)
    {
        if (sourceIds.Length != 1)
        {
            throw new InvalidOperationException($"Deck {deckQueueId} has {sourceIds.Length} live sources; refusing to archive.");
        }
        return sourceIds[0];
    }

    private static async Task<StoredRetentionCoreRows> ReadStoredRetentionCoreRowsAsync(
        DbConnection connection, DbTransaction transaction, long[] sourceIds, bool isPostgres, CancellationToken cancellationToken)
    {
        var observations = await connection.QueryAsync<RetentionCoreObservationRow>(new CommandDefinition(
            $"SELECT {IntegerProjection("o.card_id", "CardId", isPostgres)}, {IntegerProjection("o.source_id", "SourceId", isPostgres)}, {IntegerProjection("o.deck_count", "DeckCount", isPostgres)}, c.normalized_card_name AS CardName, o.category AS Category, o.board AS Board, {IntegerProjection("o.count", "Quantity", isPostgres)} FROM card_category_observations o JOIN cards c ON c.id = o.card_id WHERE o.source_id {(isPostgres ? "= ANY(@sourceIds)" : "IN @sourceIds")};",
            new { sourceIds }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        var totals = await connection.QueryAsync<RetentionCoreTotalRow>(new CommandDefinition(
            $"SELECT {IntegerProjection("t.card_id", "CardId", isPostgres)}, {IntegerProjection("t.source_id", "SourceId", isPostgres)}, {IntegerProjection("t.deck_count", "DeckCount", isPostgres)}, c.normalized_card_name AS CardName, t.board AS Board FROM card_deck_totals t JOIN cards c ON c.id = t.card_id WHERE t.source_id {(isPostgres ? "= ANY(@sourceIds)" : "IN @sourceIds")};",
            new { sourceIds }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return new StoredRetentionCoreRows(observations.ToLookup(row => row.SourceId), totals.ToLookup(row => row.SourceId));
    }

    private sealed record StoredRetentionCoreRows(
        ILookup<long, RetentionCoreObservationRow> Observations, ILookup<long, RetentionCoreTotalRow> Totals)
    {
        public StoredRetentionCore ForSource(long sourceId) => new(Observations[sourceId], Totals[sourceId]);
    }

    internal sealed record StoredRetentionCore(IEnumerable<RetentionCoreObservationRow> Observations, IEnumerable<RetentionCoreTotalRow> Totals)
    {
        internal string ComputeFingerprint() => DeckCategoryCacheWriter.ComputeCoreFingerprint(
            Observations.Select(row => (row.CardName, row.Category, row.Board, checked((int)row.Quantity))),
            Totals.Select(row => (row.CardName, row.Board)));
    }

    internal static string IntegerProjection(string column, string alias, bool isPostgres)
    {
        return isPostgres ? $"CAST({column} AS BIGINT) AS {alias}" : $"{column} AS {alias}";
    }

    private sealed record StoredRetentionFingerprintRow(long Id, string? Fingerprint);

    private sealed record StoredDeckRemovalRow(long Id, string? CommanderName, long Processed, long Skipped);

    private sealed record StoredLiveSourceRow(long SourceId, long DeckQueueId);

    internal sealed record RetentionCoreObservationRow(long CardId, long SourceId, long DeckCount, string CardName, string Category, string Board, long Quantity);

    internal sealed record RetentionCoreTotalRow(long CardId, long SourceId, long DeckCount, string CardName, string Board);

    private DbConnection CreateConnection() => _connectionInfo.CreateConnection();

    /// <summary>Maps the deck identifier and category for the board-aware baseline.</summary>
    private sealed class BoardCategoryBaselineRow
    {
        public long DeckId { get; init; }
        public string? Category { get; init; }
    }

    /// <summary>Maps category totals and pair counts used to build the global category baseline.</summary>
    private sealed class GlobalCategoryBaselineRow
    {
        public string RowType { get; init; } = string.Empty;
        public string? CategoryA { get; init; }
        public string? CategoryB { get; init; }
        public long DeckCount { get; init; }
    }

    /// <summary>Maps per-card category aggregates used to calculate category knowledge statistics.</summary>
    private sealed class CategoryKnowledgeAggregateRow
    {
        public string Category { get; init; } = string.Empty;
        public string CardName { get; init; } = string.Empty;
        public long Total { get; init; }
        public long DeckTotal { get; init; }
    }

    /// <summary>Maps deck totals by board so category rates use the matching commander or mainboard population.</summary>
    private sealed class BoardDeckTotalRow
    {
        public string Board { get; init; } = string.Empty;
        public long Total { get; init; }
    }

    /// <summary>Maps persisted source, card, board, and category counts returned from category queries.</summary>
    private sealed class CategoryDeckCountRow
    {
        public int IsArchive { get; init; }
        public long IncludedDeckCount { get; init; }
        public long FallbackDeckCount { get; init; }
        public long IncludedLabelRows { get; init; }
        public long SourceId { get; init; }
        public long CardId { get; init; }
        public string Board { get; init; } = string.Empty;
        public string Category { get; init; } = string.Empty;
        public long DeckCount { get; init; }
    }

    /// <summary>Maps normalized card names to categories when rebuilding the category lookup.</summary>
    private sealed class CardCategoryNameRow
    {
        public string NormalizedCardName { get; init; } = string.Empty;
        public string Category { get; init; } = string.Empty;
        public long ObservationRows { get; init; }
    }

    /// <summary>Identifies a card-category observation row deleted for a source, locked in key order on Postgres to avoid deadlocks.</summary>
    private sealed class CategoryObservationKey
    {
        public long CardId { get; init; }
        public string Category { get; init; } = string.Empty;
        public string Board { get; init; } = string.Empty;
    }
}
