using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Globalization;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Npgsql;
using DeckFlow.Core.Storage;

namespace DeckFlow.Core.Knowledge;

/// <summary>
/// Owns the database schema for the category-knowledge cache: table creation, migrations, and indexes.
/// </summary>
internal sealed partial class CategoryCacheSchema
{
    internal const int DefaultMinObservationRows = 5;
    // Why: Give the server time to report the lock timeout before the client command times out.
    private const int LockTimeoutCommandSlackSeconds = 4;

    private static readonly (string Name, string Definition) RetentionCoreFingerprintColumn = ("retention_core_fingerprint", "TEXT NULL");
    private static readonly ConcurrentDictionary<(RelationalDatabaseProvider Provider, string ConnectionString), SchemaState> SchemaStates = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> SearchKeyBackfills = new(StringComparer.Ordinal);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> RefreshIndexAttempts = new(StringComparer.Ordinal);
    private readonly RelationalDatabaseConnection _connectionInfo;
    private readonly string _directoryPath;
    private readonly ILogger? _logger;
    private readonly PostgresLockRetryPolicy _lockRetryPolicy;

    internal ILogger? Logger => _logger;

    /// <summary>
    /// Initializes the schema collaborator.
    /// </summary>
    /// <param name="connectionInfo">Provider and connection string details for the knowledge database.</param>
    /// <param name="directoryPath">Directory path used for SQLite directory creation; empty for non-SQLite providers.</param>
    /// <param name="logger">Optional logger for schema and index warnings.</param>
    /// <param name="lockRetryPolicy">Optional lock wait and retry settings for PostgreSQL column migrations.</param>
    internal CategoryCacheSchema(RelationalDatabaseConnection connectionInfo, string directoryPath, ILogger? logger,
        PostgresLockRetryPolicy? lockRetryPolicy = null)
    {
        _connectionInfo = connectionInfo;
        _directoryPath = directoryPath;
        _logger = logger;
        _lockRetryPolicy = lockRetryPolicy ?? PostgresLockRetryPolicy.Default;
    }

    /// <summary>
    /// Ensures the database schema and required tables exist.
    /// </summary>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <param name="ensureRetentionFingerprint">Checks the queue column even when schema initialization is cached.</param>
    internal async Task EnsureSchemaAsync(CancellationToken cancellationToken = default, bool ensureRetentionFingerprint = false)
    {
        // Why: A read-only snapshot must let queries validate the schema without trying to change it.
        if (_connectionInfo.IsSqlite
            && new SqliteConnectionStringBuilder(_connectionInfo.ConnectionString).Mode == SqliteOpenMode.ReadOnly)
        {
            return;
        }

        var state = SchemaStates.GetOrAdd((_connectionInfo.Provider, _connectionInfo.ConnectionString), _ => new SchemaState());
        if (state.IsComplete && !ensureRetentionFingerprint)
        {
            return;
        }

        await state.Gate.WaitAsync(cancellationToken);
        try
        {
            if (!state.IsComplete)
            {
                // Why: schema DDL is idempotent (IF NOT EXISTS / IF EXISTS), so a deadlock can safely retry the whole creation.
                await DeadlockRetry.ExecuteAsync(() => CreateSchemaAsync(cancellationToken), _logger, cancellationToken);
                state.IsComplete = true;
            }
            else if (ensureRetentionFingerprint)
            {
                await DeadlockRetry.ExecuteAsync(() => EnsureRetentionFingerprintColumnAsync(cancellationToken), _logger, cancellationToken);
            }
        }
        finally
        {
            state.Gate.Release();
        }
    }

    private async Task EnsureRetentionFingerprintColumnAsync(CancellationToken cancellationToken)
    {
        await using var connection = _connectionInfo.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await AddMissingColumnsAsync(connection, "deck_queue", [RetentionCoreFingerprintColumn], cancellationToken);
    }

    private async Task CreateSchemaAsync(CancellationToken cancellationToken)
    {
        if (_connectionInfo.IsSqlite)
        {
            Directory.CreateDirectory(_directoryPath);
        }

        await using var connection = _connectionInfo.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        await CreateCardsTableAsync(connection, _connectionInfo.Dialect.SurrogateIdColumnType, cancellationToken);
        var harvestedUtcColumnType = _connectionInfo.IsPostgres ? "TIMESTAMPTZ" : "TEXT";
        await CreateSourcesTableAsync(connection, _connectionInfo.Dialect.SurrogateIdColumnType, harvestedUtcColumnType, cancellationToken);
        await AddMissingColumnsAsync(connection, "sources", [("harvested_utc", harvestedUtcColumnType)], cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS deck_queue (
                id {_connectionInfo.Dialect.SurrogateIdColumnType},
                deck_id TEXT NOT NULL,
                inserted_utc TEXT NOT NULL,
                processed INTEGER NOT NULL DEFAULT 0,
                skipped INTEGER NOT NULL DEFAULT 0,
                transient_failure_count INTEGER NOT NULL DEFAULT 0,
                has_stored_live_rows INTEGER NOT NULL DEFAULT 0,
                last_checked_utc TEXT,
                commander_name TEXT NULL,
                content_hash TEXT NULL,
                archidekt_edh_bracket INTEGER NULL,
                archidekt_deck_format INTEGER NULL,
                archidekt_theorycrafted INTEGER NULL,
                archidekt_created_utc TEXT NULL,
                archidekt_updated_utc TEXT NULL,
                archidekt_metadata_captured_utc TEXT NULL,
                refresh_requested_utc TEXT NULL,
                listing_updated_seen_utc TEXT NULL,
                skip_reason TEXT NULL,
                retention_core_hash TEXT NULL,
                retention_core_fingerprint TEXT NULL
            );
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);

        await AddMissingColumnsAsync(connection, "deck_queue", new[]
                 {
                     ("content_hash", "TEXT NULL"),
                     ("archidekt_edh_bracket", "INTEGER NULL"),
                     ("archidekt_deck_format", "INTEGER NULL"),
                     ("archidekt_theorycrafted", "INTEGER NULL"),
                     ("archidekt_created_utc", "TEXT NULL"),
                     ("archidekt_updated_utc", "TEXT NULL"),
                     ("archidekt_metadata_captured_utc", "TEXT NULL"),
                     ("refresh_requested_utc", "TEXT NULL"),
                     ("listing_updated_seen_utc", "TEXT NULL"),
                     ("skip_reason", "TEXT NULL"),
                     ("retention_core_hash", "TEXT NULL"),
                     RetentionCoreFingerprintColumn,
                     ("transient_failure_count", "INTEGER NOT NULL DEFAULT 0"),
                     ("has_stored_live_rows", "INTEGER NOT NULL DEFAULT 0"),
                 }, cancellationToken);

        await using var crawlStateCommand = connection.CreateCommand();
        crawlStateCommand.CommandText = """
            CREATE TABLE IF NOT EXISTS crawl_state (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );
            """;
        await crawlStateCommand.ExecuteNonQueryAsync(cancellationToken);

        await using var readinessSeedCommand = connection.CreateCommand();
        readinessSeedCommand.CommandTimeout = DeckQueueRepository.MaintenanceCommandTimeoutSeconds;
        readinessSeedCommand.CommandText = """
            INSERT INTO crawl_state (key, value)
            SELECT 'stored_live_rows_backfill_complete', '1'
            WHERE NOT EXISTS (SELECT 1 FROM sources)
            ON CONFLICT(key) DO NOTHING;
            """;
        await readinessSeedCommand.ExecuteNonQueryAsync(cancellationToken);

        await CreateCardCategoryObservationsTableAsync(connection, _connectionInfo.IsPostgres, cancellationToken);
        await CreateCardCategorySummaryTableAsync(connection, cancellationToken);
        await CreateCardCategoryQualifiedTableAsync(connection, cancellationToken);
        await CreateCardDeckTotalsTableAsync(connection, _connectionInfo.IsPostgres, cancellationToken);
        await CreateCategoryArchiveTablesAsync(connection, _connectionInfo.IsPostgres, cancellationToken);
        if (_connectionInfo.IsPostgres)
        {
            await CreateBoardRoleSummaryTablesAsync(connection, cancellationToken);
        }

        foreach (var table in new[] { "card_category_summary", "card_category_qualified" })
        {
            await AddMissingColumnsAsync(connection, table, new[] { ("archived_rows", "INTEGER NOT NULL DEFAULT 0") }, cancellationToken);
        }
        if (_connectionInfo.IsSqlite)
        {
            await BackfillCardCategorySummaryAsync(connection, cancellationToken);
        }

        // Why: Postgres takes a table lock for CREATE INDEX even when IF NOT EXISTS finds the index.
        var existingIndexes = _connectionInfo.IsPostgres
            ? await GetPostgresIndexNamesAsync(connection, cancellationToken)
            : null;

        // Why: this table backs the harvested-commanders admin grid and is maintained
        // incrementally by DeckQueueRepository on every processed=1 write, so it must exist
        // unconditionally — it cannot live inside the optional-index swallow-failures block below,
        // or a timed-out backfill would roll back the CREATE TABLE with it (F-52-PG-01).
        const string summaryIndexSql = "CREATE UNIQUE INDEX IF NOT EXISTS ux_processed_commander_summary_lower ON processed_commander_summary(LOWER(commander_name));";
        await using var summaryTableCommand = connection.CreateCommand();
        summaryTableCommand.CommandText = $$"""
            CREATE TABLE IF NOT EXISTS processed_commander_summary (
                commander_name TEXT NOT NULL PRIMARY KEY,
                deck_count INTEGER NOT NULL,
                last_processed_utc TEXT NULL,
                commander_name_search_key TEXT NULL
            );
            {{(existingIndexes is null ? summaryIndexSql : string.Empty)}}
            """;
        await summaryTableCommand.ExecuteNonQueryAsync(cancellationToken);
        if (existingIndexes is not null)
        {
            await CreateRequiredPostgresIndexAsync(connection, summaryIndexSql, existingIndexes, cancellationToken);
        }

        await AddMissingColumnsAsync(connection, "processed_commander_summary", new[]
        {
            ("commander_name_search_key", "TEXT NULL")
        }, cancellationToken);

        // Why: summary rows can predate skipped-deck filtering, so reconcile every schema initialization.
        await using var backfillCommand = connection.CreateCommand();
        backfillCommand.CommandText = """
            UPDATE processed_commander_summary
            SET deck_count = (SELECT g.deck_count FROM (SELECT LOWER(commander_name) AS name_key, COUNT(1) AS deck_count, MAX(last_checked_utc) AS last_processed_utc FROM deck_queue WHERE processed = 1 AND skipped = 0 AND commander_name IS NOT NULL GROUP BY LOWER(commander_name)) g WHERE g.name_key = LOWER(processed_commander_summary.commander_name)),
                last_processed_utc = (SELECT g.last_processed_utc FROM (SELECT LOWER(commander_name) AS name_key, COUNT(1) AS deck_count, MAX(last_checked_utc) AS last_processed_utc FROM deck_queue WHERE processed = 1 AND skipped = 0 AND commander_name IS NOT NULL GROUP BY LOWER(commander_name)) g WHERE g.name_key = LOWER(processed_commander_summary.commander_name))
            WHERE EXISTS (SELECT 1 FROM (SELECT LOWER(commander_name) AS name_key, COUNT(1) AS deck_count, MAX(last_checked_utc) AS last_processed_utc FROM deck_queue WHERE processed = 1 AND skipped = 0 AND commander_name IS NOT NULL GROUP BY LOWER(commander_name)) g WHERE g.name_key = LOWER(processed_commander_summary.commander_name));
            DELETE FROM processed_commander_summary
            WHERE EXISTS (SELECT 1 FROM deck_queue WHERE processed = 1 AND skipped = 0)
              AND NOT EXISTS (SELECT 1 FROM deck_queue WHERE processed = 1 AND skipped = 0 AND commander_name IS NOT NULL AND LOWER(commander_name) = LOWER(processed_commander_summary.commander_name));
            INSERT INTO processed_commander_summary (commander_name, deck_count, last_processed_utc)
            SELECT g.commander_name, g.deck_count, g.last_processed_utc
            FROM (SELECT LOWER(commander_name) AS name_key, MAX(commander_name) AS commander_name, COUNT(1) AS deck_count, MAX(last_checked_utc) AS last_processed_utc FROM deck_queue WHERE processed = 1 AND skipped = 0 AND commander_name IS NOT NULL GROUP BY LOWER(commander_name)) g
            WHERE NOT EXISTS (SELECT 1 FROM processed_commander_summary s WHERE LOWER(s.commander_name) = g.name_key)
            ON CONFLICT DO NOTHING;
            """;
        backfillCommand.CommandTimeout = 60;
        try
        {
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            backfillCommand.Transaction = transaction;
            await backfillCommand.ExecuteNonQueryAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is DbException or OperationCanceledException or TimeoutException)
        {
            _logger?.LogWarning(
                exception,
                "processed_commander_summary reconciliation failed; table exists but historical commanders are refreshed when reprocessed.");
        }

        var searchKeyBackfillKey = $"{_connectionInfo.Provider}:{_connectionInfo.ConnectionString}";
        if (SearchKeyBackfills.TryAdd(searchKeyBackfillKey, 0))
        {
            try
            {
                await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                var missingSearchKeys = await connection.QueryAsync<string>(new CommandDefinition(
                    "SELECT commander_name FROM processed_commander_summary WHERE commander_name_search_key IS NULL;",
                    transaction: transaction,
                    commandTimeout: 60,
                    cancellationToken: cancellationToken)).ConfigureAwait(false);
                foreach (var commanderName in missingSearchKeys)
                {
                    await connection.ExecuteAsync(new CommandDefinition(
                        "UPDATE processed_commander_summary SET commander_name_search_key = @searchKey WHERE commander_name = @commanderName;",
                        new { commanderName, searchKey = CommanderSearchKey.Normalize(commanderName) ?? string.Empty },
                        transaction: transaction,
                        commandTimeout: 60,
                        cancellationToken: cancellationToken)).ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is DbException or OperationCanceledException or TimeoutException)
            {
                _logger?.LogWarning(
                    exception,
                    "processed_commander_summary search-key backfill failed; rows without keys are excluded until a later process starts.");
            }
        }

        await using var requiredIndexCommand = connection.CreateCommand();
        requiredIndexCommand.CommandText = """
            CREATE UNIQUE INDEX IF NOT EXISTS ux_cards_normalized ON cards(normalized_card_name);
            CREATE UNIQUE INDEX IF NOT EXISTS ux_sources_source ON sources(source);
            CREATE UNIQUE INDEX IF NOT EXISTS ux_deck_queue_deck_id ON deck_queue(deck_id);
            CREATE UNIQUE INDEX IF NOT EXISTS ux_obs_grain ON card_category_observations(source_id, card_id, category, board);
            CREATE UNIQUE INDEX IF NOT EXISTS ux_totals_grain ON card_deck_totals(source_id, card_id, board);
            """;
        requiredIndexCommand.CommandTimeout = 15;
        // Why: unique indexes are required by ON CONFLICT writes, so startup must propagate final failures.
        try
        {
            if (existingIndexes is null)
            {
                await requiredIndexCommand.ExecuteNonQueryAsync(cancellationToken);
            }
            else
            {
                foreach (var statement in requiredIndexCommand.CommandText.Split('\n'))
                {
                    await CreateRequiredPostgresIndexAsync(connection, statement, existingIndexes, cancellationToken);
                }
            }
        }
        catch (Exception exception) when (exception is DbException or OperationCanceledException or TimeoutException or PostgresLockRetryExhaustedException)
        {
            _logger?.LogWarning(
                exception,
                "Category knowledge required index creation failed during schema startup; retrying on the next ensure.");
            throw;
        }

        if (_connectionInfo.IsPostgres)
        {
            await CompactLegacyPerDeckTablesAsync(connection, cancellationToken);
        }

        await using var secondaryIndexCommand = connection.CreateCommand();
        secondaryIndexCommand.CommandText = """
            CREATE INDEX IF NOT EXISTS ix_sources_deck_queue ON sources(deck_queue_id);
            -- Why: ix_obs_card, ix_totals_card, and ix_deck_queue_processed were removed as left-prefix duplicates of wider indexes; production drops them out-of-band with DROP INDEX CONCURRENTLY.
            CREATE INDEX IF NOT EXISTS ix_deck_queue_processed_inserted_deck ON deck_queue(processed, inserted_utc, deck_id);
            -- Why: a failed statement aborts the rest of the secondary batch, so create the replacement before the drops and keep the old indexes if it fails.
            CREATE INDEX IF NOT EXISTS ix_deck_queue_commander_lower_processed ON deck_queue(LOWER(commander_name)) WHERE processed = 1;
            DROP INDEX IF EXISTS ix_deck_queue_processed_commander;
            DROP INDEX IF EXISTS ix_deck_queue_processed_commander_lower;
            CREATE INDEX IF NOT EXISTS ix_obs_card_board ON card_category_observations(card_id, board);
            -- Why: production builds this out-of-band with CREATE INDEX CONCURRENTLY before deploy because 22M rows exceed the 15 s batch timeout.
            CREATE INDEX IF NOT EXISTS ix_obs_card_category ON card_category_observations(card_id, category);
            CREATE INDEX IF NOT EXISTS ix_obs_source ON card_category_observations(source_id);
            CREATE INDEX IF NOT EXISTS ix_totals_card_board ON card_deck_totals(card_id, board);
            -- Why: pending rows are a tiny slice behind ~670k skipped rows, so dequeue and count need an index excluding skipped rows; production builds it out-of-band with CREATE INDEX CONCURRENTLY before deploy.
            CREATE INDEX IF NOT EXISTS ix_deck_queue_pending ON deck_queue(inserted_utc, id) WHERE processed = 0 AND skipped = 0;
            -- Why: see docs/ops/harvest-retention-rollout.md.
            CREATE INDEX IF NOT EXISTS ix_deck_queue_processed_last_checked ON deck_queue(last_checked_utc) WHERE processed = 1 AND skipped = 0;
            """;
        secondaryIndexCommand.CommandTimeout = 15;
        // Why: secondary indexes improve read performance, but failure must not block category operations.
        // Build heavy production indexes out-of-band with CREATE INDEX CONCURRENTLY.
        try
        {
            if (existingIndexes is not null)
            {
                secondaryIndexCommand.CommandText = FilterSecondaryIndexStatements(secondaryIndexCommand.CommandText, existingIndexes);
            }

            if (secondaryIndexCommand.CommandText.Length != 0)
            {
                await secondaryIndexCommand.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        catch (Exception exception) when (exception is DbException or TimeoutException ||
            (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            _logger?.LogWarning(
                exception,
                "Category knowledge secondary index creation failed during schema startup; reads may be slower until indexes are created.");
        }

        var refreshIndexKey = $"{_connectionInfo.Provider}:{_connectionInfo.ConnectionString}";
        if (!RefreshIndexAttempts.TryAdd(refreshIndexKey, 0))
        {
            return;
        }

        // Why: the drain remains correct without this index; retrying a locking non-concurrent build can stall harvest writes, so production builds it out-of-band.
        await using var refreshIndexCommand = connection.CreateCommand();
        refreshIndexCommand.CommandText = "CREATE INDEX IF NOT EXISTS ix_deck_queue_refresh_pending ON deck_queue(inserted_utc, deck_id) WHERE processed = 0 AND skipped = 0 AND refresh_requested_utc IS NOT NULL;";
        refreshIndexCommand.CommandTimeout = 15;
        try
        {
            if (existingIndexes?.Contains("ix_deck_queue_refresh_pending") != true)
            {
                await refreshIndexCommand.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        catch (Exception exception) when (exception is DbException or OperationCanceledException or TimeoutException)
        {
            _logger?.LogWarning(exception, "deck_queue refresh index creation failed; refresh drain continues without it.");
        }

        await using var storedLiveIndexCommand = connection.CreateCommand();
        storedLiveIndexCommand.CommandText = "CREATE INDEX IF NOT EXISTS ix_deck_queue_stored_live ON deck_queue(LOWER(commander_name)) WHERE has_stored_live_rows = 1;";
        storedLiveIndexCommand.CommandTimeout = 15;
        try
        {
            if (existingIndexes?.Contains("ix_deck_queue_stored_live") != true)
            {
                await storedLiveIndexCommand.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        catch (Exception exception) when (exception is DbException or OperationCanceledException or TimeoutException)
        {
            _logger?.LogWarning(exception, "deck_queue stored-live index creation failed; maintenance reads are slower until it is built.");
        }
    }

    /// <summary>Reads the startup snapshot of index names in the active PostgreSQL schema.</summary>
    private static async Task<IReadOnlySet<string>> GetPostgresIndexNamesAsync(
        DbConnection connection, CancellationToken cancellationToken)
    {
        var names = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT indexname FROM pg_indexes WHERE schemaname = current_schema()",
            cancellationToken: cancellationToken));
        return new HashSet<string>(names, StringComparer.Ordinal);
    }

    /// <summary>Creates a required index if it is still missing when a retry attempt starts.</summary>
    private async Task CreateRequiredPostgresIndexAsync(
        DbConnection connection, string statement, IReadOnlySet<string> existingIndexes, CancellationToken cancellationToken)
    {
        var indexName = GetStartupIndexName(statement);
        if (existingIndexes.Contains(indexName))
        {
            return;
        }

        await ExecutePostgresSchemaChangeAsync(connection, indexName, async token =>
        {
            // Why: another startup may have built this index while we were waiting to retry.
            var exists = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
                "SELECT EXISTS (SELECT 1 FROM pg_indexes WHERE schemaname = current_schema() AND indexname = @indexName)",
                new { indexName }, cancellationToken: token));
            if (!exists)
            {
                await ExecuteSchemaDdlAsync(connection, statement, token);
            }
        }, cancellationToken);
    }

    /// <summary>Keeps secondary index changes still needed in PostgreSQL, in their original order.</summary>
    private static string FilterSecondaryIndexStatements(string sql, IReadOnlySet<string> existingIndexes)
    {
        var lines = new List<string>();
        var hasStatements = false;
        foreach (var line in sql.Split('\n'))
        {
            if (line.StartsWith("--", StringComparison.Ordinal))
            {
                lines.Add(line);
                continue;
            }

            var isDrop = line.StartsWith("DROP INDEX ", StringComparison.Ordinal);
            if (existingIndexes.Contains(GetStartupIndexName(line)) == isDrop)
            {
                lines.Add(line);
                hasStatements = true;
            }
        }

        return hasStatements ? string.Join('\n', lines) : string.Empty;
    }

    /// <summary>Extracts the unquoted name after EXISTS from a single startup index statement.</summary>
    private static string GetStartupIndexName(string statement)
    {
        const string existsClauseEnd = " EXISTS ";
        var name = statement.AsSpan(statement.IndexOf(existsClauseEnd, StringComparison.Ordinal) + existsClauseEnd.Length);
        return name[..name.IndexOfAny(' ', ';')].ToString();
    }

    private sealed class SchemaState
    {
        internal readonly SemaphoreSlim Gate = new(1, 1);
        internal volatile bool IsComplete;
        internal volatile bool IsQualifiedBackfilled;
    }

    internal async Task EnsureCardCategoryQualifiedBackfilledAsync(CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        var state = SchemaStates.GetOrAdd((_connectionInfo.Provider, _connectionInfo.ConnectionString), _ => new SchemaState());
        if (state.IsQualifiedBackfilled)
        {
            return;
        }

        await state.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!state.IsQualifiedBackfilled)
            {
                // Why: this scan can cover millions of summary rows, so readers only probe and fall back; writers and startup invoke it explicitly.
                await using var connection = _connectionInfo.CreateConnection();
                await connection.OpenAsync(CancellationToken.None).ConfigureAwait(false);
                await BackfillCardCategoryQualifiedAsync(connection, CancellationToken.None).ConfigureAwait(false);
                state.IsQualifiedBackfilled = true;
            }
        }
        finally
        {
            state.Gate.Release();
        }
    }

    internal async Task<bool> IsCardCategoryQualifiedBackfilledAsync(
        CancellationToken cancellationToken = default,
        int? commandTimeoutSeconds = null)
    {
        await EnsureSchemaAsync(cancellationToken).ConfigureAwait(false);
        var state = SchemaStates.GetOrAdd((_connectionInfo.Provider, _connectionInfo.ConnectionString), _ => new SchemaState());
        if (state.IsQualifiedBackfilled)
        {
            return true;
        }

        await using var connection = _connectionInfo.CreateConnection();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM card_category_qualified);";
        if (commandTimeoutSeconds is int timeoutSeconds)
        {
            command.CommandTimeout = timeoutSeconds;
        }
        if (!Convert.ToBoolean(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)))
        {
            return false;
        }

        state.IsQualifiedBackfilled = true;
        return true;
    }

    private async Task AddMissingColumnsAsync(
        DbConnection connection,
        string table,
        IEnumerable<(string Name, string Definition)> columns,
        CancellationToken cancellationToken)
    {
        var existingColumns = await GetTableColumnsAsync(connection, table, cancellationToken);
        foreach (var (name, definition) in columns)
        {
            if (_connectionInfo.IsPostgres && !existingColumns.Contains(name))
            {
                await ExecutePostgresSchemaChangeAsync(connection, table + "." + name, async token =>
                {
                    var currentColumns = await GetTableColumnsAsync(connection, table, token);
                    await AddColumnAsync(connection, table, name, definition, currentColumns, token);
                }, cancellationToken);
            }
            else
            {
                await AddColumnAsync(connection, table, name, definition, existingColumns, cancellationToken);
            }
        }
    }

    /// <summary>Runs a PostgreSQL schema change with a usable connection on every attempt.</summary>
    private Task ExecutePostgresSchemaChangeAsync(
        DbConnection connection, string operationName, Func<CancellationToken, Task> attempt, CancellationToken cancellationToken)
    {
        return PostgresLockRetry.ExecuteAsync(async token =>
        {
            // Why: Reopen a broken connector on the same connection so a one-slot pool can make progress.
            if (connection.State != ConnectionState.Open)
            {
                await connection.CloseAsync();
                await connection.OpenAsync(token);
            }

            await attempt(token);
        }, _lockRetryPolicy, _logger, operationName, cancellationToken);
    }

    private async Task AddColumnAsync(
        DbConnection connection,
        string table,
        string name,
        string definition,
        IReadOnlySet<string> existingColumns,
        CancellationToken cancellationToken)
    {
        if (existingColumns.Contains(name))
        {
            if (_connectionInfo.IsPostgres)
            {
                _logger?.LogDebug("Skipping {ColumnName} column migration on {TableName}; the column already exists.", name, table);
            }

            return;
        }

        try
        {
            await ExecuteSchemaDdlAsync(connection, $"ALTER TABLE {table} ADD COLUMN {name} {definition};", cancellationToken);
        }
        catch (DbException exception) when (IsDuplicateColumn(exception))
        {
            _logger?.LogDebug(exception, "Ignoring concurrent duplicate {ColumnName} column migration on {TableName}.", name, table);
        }
    }

    /// <summary>Executes schema DDL with a transaction-local lock timeout in PostgreSQL.</summary>
    private async Task ExecuteSchemaDdlAsync(DbConnection connection, string commandText, CancellationToken cancellationToken)
    {
        // Why: Disposing an uncommitted transaction rolls it back before the connection is reused.
        await using var transaction = _connectionInfo.IsPostgres
            ? await connection.BeginTransactionAsync(cancellationToken)
            : null;
        using var command = connection.CreateCommand();
        if (transaction is not null)
        {
            command.Transaction = transaction;
            var lockTimeout = _lockRetryPolicy.LockTimeout;
            command.CommandTimeout = (int)Math.Ceiling(lockTimeout.TotalSeconds) + LockTimeoutCommandSlackSeconds;
            commandText = $"{FormatLocalLockTimeout(lockTimeout)}\n{commandText}";
        }
        command.CommandText = commandText;

        await command.ExecuteNonQueryAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    private static string FormatLocalLockTimeout(TimeSpan lockTimeout)
    {
        var milliseconds = Math.Ceiling(lockTimeout.TotalMilliseconds).ToString("0", CultureInfo.InvariantCulture);
        return $"SET LOCAL lock_timeout = '{milliseconds}ms';";
    }

    private static bool IsDuplicateColumn(DbException exception)
        => exception is PostgresException postgresException && postgresException.SqlState == "42701"
           || exception.Message.Contains("duplicate column name", StringComparison.OrdinalIgnoreCase);

    private static async Task CreateCardsTableAsync(DbConnection connection, string surrogateIdColumnType, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS cards (
                id {surrogateIdColumnType},
                normalized_card_name TEXT NOT NULL,
                display_name TEXT NOT NULL
            );
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task CreateSourcesTableAsync(DbConnection connection, string surrogateIdColumnType, string harvestedUtcColumnType, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        // Why: every source string is interned once so facts carry source_id;
        // deck_queue remains the harvest queue and URL/EDHREC sources stay out of it.
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS sources (
                id {surrogateIdColumnType},
                source TEXT NOT NULL,
                deck_queue_id INTEGER NULL,
                harvested_utc {harvestedUtcColumnType}
            );
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task CompactLegacyPerDeckTablesAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        await CompactLegacyPerDeckTableAsync(connection, "card_category_observations", "ux_obs_grain", cancellationToken);
        await CompactLegacyPerDeckTableAsync(connection, "card_deck_totals", "ux_totals_grain", cancellationToken);
    }

    private async Task CompactLegacyPerDeckTableAsync(DbConnection connection, string tableName, string grainIndexName, CancellationToken cancellationToken)
    {
        try
        {
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var hasId = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
                "SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = @tableName AND column_name = 'id');",
                new { tableName }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
            if (!hasId)
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return;
            }

            var primaryKeyName = await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
                "SELECT con.conname FROM pg_constraint con INNER JOIN pg_class rel ON rel.oid = con.conrelid INNER JOIN pg_namespace nsp ON nsp.oid = rel.relnamespace WHERE rel.relname = @tableName AND nsp.nspname = current_schema() AND con.contype = 'p';",
                new { tableName }, transaction: transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            var dropConstraint = primaryKeyName is not null && primaryKeyName != grainIndexName
                ? $"ALTER TABLE {QuotePostgresIdentifier(tableName)} DROP CONSTRAINT {QuotePostgresIdentifier(primaryKeyName)};"
                : string.Empty;
            command.CommandText = $"""
                {FormatLocalLockTimeout(TimeSpan.FromSeconds(5))}
                {dropConstraint}
                ALTER TABLE {QuotePostgresIdentifier(tableName)} DROP COLUMN id;
                ALTER TABLE {QuotePostgresIdentifier(tableName)} ADD CONSTRAINT {QuotePostgresIdentifier(grainIndexName)} PRIMARY KEY USING INDEX {QuotePostgresIdentifier(grainIndexName)};
                """;
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is DbException or TimeoutException || exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            _logger?.LogWarning(exception, "Per-deck schema compaction failed for {TableName}; retrying on the next ensure.", tableName);
        }
    }

    private static string QuotePostgresIdentifier(string identifier) => $"\"{identifier.Replace("\"", "\"\"")}\"";

    private static async Task CreateCardCategoryObservationsTableAsync(DbConnection connection, bool isPostgres, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        // Why: the write path owns fact/dimension integrity uniformly across dialects;
        // hard DB constraints would behave differently across SQLite and Postgres.
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS card_category_observations (
                source_id INTEGER NOT NULL,
                card_id INTEGER NOT NULL,
                card_name TEXT NOT NULL,
                category TEXT NOT NULL,
                board TEXT NOT NULL DEFAULT 'mainboard',
                deck_count INTEGER NOT NULL DEFAULT 0,
                count INTEGER NOT NULL,
                last_seen_utc TEXT NOT NULL{(isPostgres ? ",\n                CONSTRAINT ux_obs_grain PRIMARY KEY (source_id, card_id, category, board)" : string.Empty)}
            );
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task CreateCardDeckTotalsTableAsync(DbConnection connection, bool isPostgres, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS card_deck_totals (
                source_id INTEGER NOT NULL,
                card_id INTEGER NOT NULL,
                board TEXT NOT NULL DEFAULT 'mainboard',
                deck_count INTEGER NOT NULL DEFAULT 0,
                last_seen_utc TEXT NOT NULL{(isPostgres ? ",\n                CONSTRAINT ux_totals_grain PRIMARY KEY (source_id, card_id, board)" : string.Empty)}
            );
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task CreateCategoryArchiveTablesAsync(DbConnection connection, bool isPostgres, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS card_category_archive (
                card_id INTEGER NOT NULL,
                category TEXT NOT NULL,
                board TEXT NOT NULL,
                raw_rows INTEGER NOT NULL,
                PRIMARY KEY (card_id, category, board)
            );
            CREATE TABLE IF NOT EXISTS card_category_deck_archive (
                card_id INTEGER NOT NULL,
                canonical_category TEXT NOT NULL,
                board TEXT NOT NULL,
                included_deck_count INTEGER NOT NULL,
                fallback_deck_count INTEGER NOT NULL,
                included_label_rows INTEGER NOT NULL,
                PRIMARY KEY (card_id, canonical_category, board)
            );
            CREATE TABLE IF NOT EXISTS card_deck_totals_archive (
                card_id INTEGER NOT NULL,
                board TEXT NOT NULL,
                deck_count INTEGER NOT NULL,
                PRIMARY KEY (card_id, board)
            );
            CREATE TABLE IF NOT EXISTS deck_category_archive_manifest (
                deck_queue_id {(isPostgres ? "BIGINT" : "INTEGER")} NOT NULL PRIMARY KEY,
                archived_utc TEXT NOT NULL,
                format_version INTEGER NOT NULL,
                payload {(isPostgres ? "BYTEA" : "BLOB")} NOT NULL
            );
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task CreateCardCategorySummaryTableAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            CREATE TABLE IF NOT EXISTS card_category_summary (
                card_id INTEGER NOT NULL,
                category TEXT NOT NULL,
                observation_rows INTEGER NOT NULL,
                archived_rows INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (card_id, category)
            );
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task CreateCardCategoryQualifiedTableAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS card_category_qualified (
                card_id INTEGER NOT NULL,
                category TEXT NOT NULL,
                observation_rows INTEGER NOT NULL,
                archived_rows INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (card_id, category)
            );
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task BackfillCardCategorySummaryAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        // Why: a populated summary is maintained incrementally, so avoid a full observation-index scan on every schema check.
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM card_category_summary);";
        if (Convert.ToBoolean(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)))
        {
            return;
        }

        command.CommandText = """
            INSERT INTO card_category_summary (card_id, category, observation_rows)
            SELECT card_id, category, COUNT(*)
            FROM card_category_observations
            WHERE EXISTS (SELECT 1 FROM card_category_observations)
              AND NOT EXISTS (SELECT 1 FROM card_category_summary)
            GROUP BY card_id, category;
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task BackfillCardCategoryQualifiedAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 300;
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM card_category_qualified);";
        if (Convert.ToBoolean(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)))
        {
            return;
        }

        if (connection is NpgsqlConnection)
        {
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            command.Transaction = transaction;
            // Why: writers invoke this before their first summary write; summary-then-qualified locking preserves a complete snapshot and prevents deadlocks.
            command.CommandText = "LOCK TABLE card_category_summary IN SHARE ROW EXCLUSIVE MODE; LOCK TABLE card_category_qualified IN SHARE ROW EXCLUSIVE MODE;";
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

            command.CommandText = "SELECT EXISTS(SELECT 1 FROM card_category_qualified);";
            if (Convert.ToBoolean(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)))
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return;
            }

            command.CommandText = """
                INSERT INTO card_category_qualified (card_id, category, observation_rows, archived_rows)
                SELECT card_id, category, observation_rows, archived_rows
                FROM card_category_summary
                WHERE observation_rows + archived_rows >= @minObservationRows
                  AND NOT EXISTS (SELECT 1 FROM card_category_qualified)
                ON CONFLICT (card_id, category) DO NOTHING;
                """;
            var postgresParameter = command.CreateParameter();
            postgresParameter.ParameterName = "@minObservationRows";
            postgresParameter.Value = DefaultMinObservationRows;
            command.Parameters.Add(postgresParameter);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        command.CommandText = """
            INSERT INTO card_category_qualified (card_id, category, observation_rows, archived_rows)
            SELECT card_id, category, observation_rows, archived_rows
            FROM card_category_summary
            WHERE observation_rows + archived_rows >= @minObservationRows
              AND NOT EXISTS (SELECT 1 FROM card_category_qualified)
            ON CONFLICT (card_id, category) DO NOTHING;
            """;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@minObservationRows";
        parameter.Value = DefaultMinObservationRows;
        command.Parameters.Add(parameter);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<IReadOnlySet<string>> GetTableColumnsAsync(DbConnection connection, string tableName, CancellationToken cancellationToken)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (_connectionInfo.IsSqlite)
        {
            var rows = await connection.QueryAsync<SqliteTableInfoRow>(new CommandDefinition(
                $"PRAGMA table_info({tableName});",
                cancellationToken: cancellationToken)).ConfigureAwait(false);
            foreach (var row in rows)
            {
                if (!string.IsNullOrWhiteSpace(row.Name))
                {
                    columns.Add(row.Name);
                }
            }

            return columns;
        }

        var pgColumns = await connection.QueryAsync<string>(new CommandDefinition(
            """
            SELECT column_name
            FROM information_schema.columns
            WHERE table_schema = current_schema()
              AND table_name = @tableName
            ORDER BY ordinal_position;
            """,
            new { tableName },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        foreach (var column in pgColumns)
        {
            if (!string.IsNullOrWhiteSpace(column))
            {
                columns.Add(column);
            }
        }

        return columns;
    }

    /// <summary>Maps SQLite table-info rows so cache migrations can detect existing columns.</summary>
    private sealed class SqliteTableInfoRow
    {
        public string Name { get; init; } = string.Empty;
    }
}
