using System.Data;
using System.Data.Common;
using DeckFlow.Core.Reporting;
using Dapper;
using Microsoft.Extensions.Logging;

namespace DeckFlow.Core.Knowledge;

internal sealed partial class CardCategoryRepository
{
    internal const long BoardRoleSummaryAdvisoryLockKey = 0x44464C4F57524F4C; // DFLOWROL
    private const int BuildRecordCommandTimeoutSeconds = 15;

    private static async Task<CardDeckTotals?> ReadPublishedCardDeckTotalsAsync(
        DbConnection connection, string normalized, string? boardFilter, CancellationToken cancellationToken)
    {
        // Why: reading all published boards avoids a live scan when the requested board is absent.
        var rows = (await connection.QueryAsync<BoardDeckTotalRow>(new CommandDefinition(
            """
            SELECT p.board, CAST(SUM(p.decks) AS bigint) AS total
            FROM cards c
            CROSS JOIN board_role_summary_current pointer
            JOIN board_role_summary_presence p ON p.generation = pointer.generation AND p.card_id = c.id
            WHERE c.normalized_card_name = @normalized
            GROUP BY p.board;
            """,
            new { normalized },
            cancellationToken: cancellationToken)).ConfigureAwait(false)).AsList();

        if (rows.Count == 0)
        {
            return null;
        }

        var board = boardFilter is null ? null : NormalizeBoard(boardFilter);
        return BuildCardDeckTotals(board is null ? rows : rows.Where(row => row.Board == board));
    }

    private static async Task<IReadOnlyDictionary<string, int>> ReadPublishedCategoryDeckCountsAsync(
        DbConnection connection, string normalized, CancellationToken cancellationToken)
    {
        // Why: the published summary avoids grouping all live observations for heavily tagged cards.
        return (await connection.QueryAsync<(string Category, long DeckCount)>(new CommandDefinition(
                """
                SELECT r.category, CAST(SUM(r.decks) AS bigint)
                FROM cards c
                CROSS JOIN board_role_summary_current pointer
                JOIN board_role_summary_roles r ON r.generation = pointer.generation AND r.card_id = c.id
                WHERE c.normalized_card_name = @normalized
                GROUP BY r.category;
                """,
                new { normalized },
                cancellationToken: cancellationToken)).ConfigureAwait(false))
                .ToDictionary(row => row.Category, row => checked((int)row.DeckCount), StringComparer.Ordinal);
    }

    internal async Task<BoardRoleSummaryBuildHandle?> BeginBoardRoleSummaryBuildAsync(CancellationToken cancellationToken = default)
    {
        await EnsureBoardRoleSummarySchemaAsync(cancellationToken).ConfigureAwait(false);
        var connection = CreateConnection();
        DbTransaction? transaction = null;
        var handedOff = false;
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);
            // Why: this first SELECT pins the snapshot and reserves the same transaction for the worker.
            if (await connection.QuerySingleAsync<bool>(new CommandDefinition(
                    "SELECT pg_try_advisory_xact_lock(@key);", new { key = BoardRoleSummaryAdvisoryLockKey },
                    transaction, cancellationToken: cancellationToken)).ConfigureAwait(false))
            {
                var handle = new BoardRoleSummaryBuildHandle(this, connection, transaction);
                handedOff = true;
                return handle;
            }

            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return null;
        }
        finally
        {
            if (!handedOff)
            {
                try
                {
                    if (transaction is not null)
                    {
                        await transaction.DisposeAsync().ConfigureAwait(false);
                    }
                }
                finally
                {
                    await connection.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
    }

    internal async Task<BoardRoleSummaryBuildOutcome> RunBoardRoleSummaryBuildAsync(
        BoardRoleSummaryBuildHandle handle,
        Guid? runId,
        BoardRoleSummaryBuildOptions? options,
        Func<BoardRoleSummaryBuildProgress, CancellationToken, Task>? heartbeat,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(handle);
        options ??= new BoardRoleSummaryBuildOptions();
        handle.Claim(this);

        CancellationTokenSource? deadline = null;
        CancellationToken buildToken = default;
        var rangesDone = 0;
        var rangesTotal = 0;
        BoardRoleSummaryBuildRecord terminalRecord;
        var committed = false;

        async Task<CommandDefinition> PrepareCommandAsync(string phase, int timeout, string sql, object? parameters = null)
        {
            buildToken.ThrowIfCancellationRequested();
            if (heartbeat is not null)
            {
                await heartbeat(new BoardRoleSummaryBuildProgress(phase, rangesDone, rangesTotal, timeout), buildToken)
                    .WaitAsync(buildToken).ConfigureAwait(false);
            }

            await handle.Connection.ExecuteAsync(new CommandDefinition(
                $"SET LOCAL statement_timeout = {timeout * 1000};", transaction: handle.Transaction,
                commandTimeout: timeout, cancellationToken: buildToken)).ConfigureAwait(false);
            return new CommandDefinition(sql, parameters, handle.Transaction, timeout, cancellationToken: buildToken);
        }

        async Task<int> ExecuteAsync(string phase, int timeout, string sql, object? parameters = null)
            => await handle.Connection.ExecuteAsync(await PrepareCommandAsync(phase, timeout, sql, parameters).ConfigureAwait(false))
                .ConfigureAwait(false);

        try
        {
            options.Validate();
            deadline = new CancellationTokenSource(options.BuildTimeout);
            using var buildCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
            buildToken = buildCancellation.Token;

            var rangeTimeout = options.RangeTimeoutSeconds;
            var publishTimeout = options.PublishTimeoutSeconds;
            var bounds = (await handle.Connection.QueryAsync<int>(await PrepareCommandAsync(
                    "Discover deck ranges", rangeTimeout, BoardRoleSummaryRangeBoundsSql, new { options.DecksPerRange })
                .ConfigureAwait(false)).ConfigureAwait(false)).ToArray();
            rangesTotal = bounds.Length;
            await ExecuteAsync("Create accumulator", rangeTimeout, CreateBoardRoleSummaryAccumulatorSql).ConfigureAwait(false);
            await ExecuteAsync("Normalize labels", publishTimeout, NormalizeBoardRoleSummaryLabelsSql, BoardRoleEligibilityParameters)
                .ConfigureAwait(false);

            var captured = await handle.Connection.QuerySingleAsync<string>(new CommandDefinition(
                "SELECT current_setting('enable_nestloop');", transaction: handle.Transaction,
                commandTimeout: rangeTimeout, cancellationToken: buildToken)).ConfigureAwait(false);

            // Why: Disabling nested loops avoids a nested-loop presence match. The per-source lateral reads still run.
            await handle.Connection.ExecuteAsync(new CommandDefinition(
                "SET LOCAL enable_nestloop = off;", transaction: handle.Transaction,
                commandTimeout: rangeTimeout, cancellationToken: buildToken)).ConfigureAwait(false);

            for (var index = 0; index < bounds.Length; index++)
            {
                var parameters = new DynamicParameters();
                parameters.Add("lower", bounds[index]);
                var hasUpperBound = index + 1 < bounds.Length;
                if (hasUpperBound)
                {
                    parameters.Add("upper", bounds[index + 1]);
                }

                await ExecuteAsync("Accumulate deck range", rangeTimeout, BuildBoardRoleSummaryRangeSql(hasUpperBound), parameters)
                    .ConfigureAwait(false);
                rangesDone++;
            }

            await handle.Connection.ExecuteAsync(new CommandDefinition(
                "SELECT set_config('enable_nestloop', @captured, true);", new { captured }, transaction: handle.Transaction,
                commandTimeout: publishTimeout, cancellationToken: buildToken)).ConfigureAwait(false);

            await ExecuteAsync("Accumulate archived roles", publishTimeout, AccumulateBoardRoleArchiveSql).ConfigureAwait(false);
            await ExecuteAsync("Accumulate archived presence", publishTimeout, AccumulateBoardRolePresenceArchiveSql).ConfigureAwait(false);

            var generation = new { buildId = handle.BuildId };
            var roleRows = await ExecuteAsync("Write generation roles", publishTimeout, WriteBoardRoleSummaryRolesSql, generation)
                .ConfigureAwait(false);
            var presenceRows = await ExecuteAsync("Write generation presence", publishTimeout, WriteBoardRoleSummaryPresenceSql, generation)
                .ConfigureAwait(false);
            var previous = await handle.Connection.QuerySingleOrDefaultAsync<Guid?>(await PrepareCommandAsync(
                    "Publish generation pointer", publishTimeout, PublishBoardRoleSummaryPointerSql, generation).ConfigureAwait(false))
                .ConfigureAwait(false);
            if (previous.HasValue)
            {
                await ExecuteAsync("Delete previous roles", publishTimeout,
                    "DELETE FROM board_role_summary_roles WHERE generation = @previous;", new { previous }).ConfigureAwait(false);
                await ExecuteAsync("Delete previous presence", publishTimeout,
                    "DELETE FROM board_role_summary_presence WHERE generation = @previous;", new { previous }).ConfigureAwait(false);
            }

            terminalRecord = CreateBuildRecord(handle.BuildId, runId, handle.StartedUtc, BoardRoleSummaryBuildStatus.Succeeded,
                rangesDone, rangesTotal) with
            {
                RoleRows = roleRows,
                PresenceRows = presenceRows
            };
            await ExecuteAsync("Record successful build", publishTimeout, InsertBoardRoleSummaryBuildSql,
                BuildRecordParameters(terminalRecord)).ConfigureAwait(false);

            // Why: execute COMMIT as a command so both timeout limits also cover the publish commit.
            await ExecuteAsync("Commit generation", publishTimeout, "COMMIT;").ConfigureAwait(false);
            committed = true;
        }
        catch (Exception exception)
        {
            var cancelled = deadline is not null && cancellationToken.IsCancellationRequested;
            var status = cancelled ? BoardRoleSummaryBuildStatus.Cancelled : BoardRoleSummaryBuildStatus.Failed;
            var error = deadline?.IsCancellationRequested == true && !cancelled
                ? $"The rebuild exceeded its {options.BuildTimeout} time limit. {exception.Message}"
                : exception.Message;
            terminalRecord = CreateBuildRecord(handle.BuildId, runId, handle.StartedUtc, status, rangesDone, rangesTotal, error);
            _schema.Logger?.Log(cancelled ? LogLevel.Information : LogLevel.Warning, exception,
                "Board-role summary build {BuildId} reached {BuildStatus} before outcome resolution", handle.BuildId, status);
        }
        finally
        {
            deadline?.Dispose();
            await ReleaseBoardRoleSummaryBuildAsync(handle).ConfigureAwait(false);
        }

        return committed
            ? new BoardRoleSummaryBuildOutcome(handle.BuildId, terminalRecord)
            : await ResolveBoardRoleSummaryBuildAsync(terminalRecord).ConfigureAwait(false);
    }

    internal async Task<BoardRoleSummaryBuildOutcome> CancelBoardRoleSummaryBuildAsync(BoardRoleSummaryBuildHandle handle, Guid? runId)
    {
        ArgumentNullException.ThrowIfNull(handle);
        handle.Claim(this);
        await ReleaseBoardRoleSummaryBuildAsync(handle).ConfigureAwait(false);
        return await ResolveBoardRoleSummaryBuildAsync(CreateBuildRecord(
            handle.BuildId, runId, handle.StartedUtc, BoardRoleSummaryBuildStatus.Cancelled)).ConfigureAwait(false);
    }

    private async Task ReleaseBoardRoleSummaryBuildAsync(BoardRoleSummaryBuildHandle handle)
    {
        try
        {
            await handle.DisposeResourcesAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _schema.Logger?.LogWarning(exception, "Could not release board-role summary build {BuildId}", handle.BuildId);
        }
    }

    internal async Task<BoardRoleSummaryBuildOutcome> ResolveBoardRoleSummaryBuildAsync(BoardRoleSummaryBuildRecord failure)
    {
        // Why: a cancelled worker still needs to resolve a possibly committed publish on a fresh connection.
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(BuildRecordCommandTimeoutSeconds));
        var cancellationToken = deadline.Token;
        try
        {
            await using var connection = CreateConnection();
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await connection.ExecuteAsync(new CommandDefinition(
                InsertBoardRoleSummaryBuildSql + "\nON CONFLICT (build_id) DO NOTHING;",
                BuildRecordParameters(failure), commandTimeout: BuildRecordCommandTimeoutSeconds,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
            // Why: the insert waits for a conflicting commit, and a separate statement can then see its row.
            var record = await connection.QuerySingleAsync<BoardRoleSummaryBuildRecord>(new CommandDefinition(
                SelectBoardRoleSummaryBuildSql + " WHERE build_id = @BuildId;",
                new { failure.BuildId }, commandTimeout: BuildRecordCommandTimeoutSeconds,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
            return new BoardRoleSummaryBuildOutcome(failure.BuildId, record);
        }
        catch (Exception exception)
        {
            _schema.Logger?.LogWarning(exception, "Unknown outcome for board-role summary build {BuildId}", failure.BuildId);
            return new BoardRoleSummaryBuildOutcome(failure.BuildId, null);
        }
    }

    internal async Task<Guid> RecordRejectedBoardRoleSummaryBuildAsync(
        DbTransaction transaction,
        Guid runId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        RequirePostgresBoardRoleSummary();
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var connection = transaction.Connection ?? throw new InvalidOperationException("The transaction must be active.");
        var record = CreateBuildRecord(Guid.NewGuid(), runId, DateTime.UtcNow, BoardRoleSummaryBuildStatus.Rejected, error: reason);
        await connection.ExecuteAsync(new CommandDefinition(InsertBoardRoleSummaryBuildSql,
            BuildRecordParameters(record), transaction, BuildRecordCommandTimeoutSeconds, cancellationToken: cancellationToken))
            .ConfigureAwait(false);
        return record.BuildId;
    }

    internal async Task<bool> HasSucceededBoardRoleSummaryBuildAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        await EnsureBoardRoleSummarySchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = CreateConnection();
        return await connection.QuerySingleAsync<bool>(new CommandDefinition("""
            SELECT EXISTS (
                SELECT 1 FROM board_role_summary_builds WHERE maintenance_run_id = @runId AND status = 'Succeeded'
            );
            """, new { runId }, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    internal async Task<BoardRoleSummaryBuildRecord?> GetSucceededBoardRoleSummaryBuildAsync(
        Guid runId, CancellationToken cancellationToken = default)
    {
        await EnsureBoardRoleSummarySchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = CreateConnection();
        return await connection.QuerySingleOrDefaultAsync<BoardRoleSummaryBuildRecord>(new CommandDefinition(
            SelectBoardRoleSummaryBuildSql + " WHERE maintenance_run_id = @runId AND status = 'Succeeded' ORDER BY ended_utc DESC, build_id DESC LIMIT 1;",
            new { runId }, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    internal async Task<DateTime?> GetLatestSucceededBoardRoleSummaryBuildEndUtcAsync(CancellationToken cancellationToken = default)
    {
        await EnsureBoardRoleSummarySchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = CreateConnection();
        return await connection.QuerySingleOrDefaultAsync<DateTime?>(new CommandDefinition("""
            SELECT ended_utc FROM board_role_summary_builds WHERE status = 'Succeeded' ORDER BY ended_utc DESC LIMIT 1;
            """, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    internal async Task<BoardRoleSummaryBuildRecord?> GetLatestNonRejectedBoardRoleSummaryBuildAsync(CancellationToken cancellationToken = default)
    {
        await EnsureBoardRoleSummarySchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = CreateConnection();
        return await connection.QuerySingleOrDefaultAsync<BoardRoleSummaryBuildRecord>(new CommandDefinition(
            SelectBoardRoleSummaryBuildSql + " WHERE status <> 'Rejected' ORDER BY ended_utc DESC, build_id DESC LIMIT 1;",
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    internal async Task<IReadOnlyList<BoardRoleSummaryBuildRecord>> GetRecentBoardRoleSummaryBuildsAsync(
        int limit, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        await EnsureBoardRoleSummarySchemaAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = CreateConnection();
        var rows = await connection.QueryAsync<BoardRoleSummaryBuildRecord>(new CommandDefinition(
            SelectBoardRoleSummaryBuildSql + " ORDER BY ended_utc DESC, build_id DESC LIMIT @limit;",
            new { limit }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.AsList();
    }

    private Task EnsureBoardRoleSummarySchemaAsync(CancellationToken cancellationToken)
    {
        RequirePostgresBoardRoleSummary();
        return _schema.EnsureSchemaAsync(cancellationToken);
    }

    private void RequirePostgresBoardRoleSummary()
    {
        if (!_connectionInfo.IsPostgres)
        {
            throw new NotSupportedException("Board-role summary builds require Postgres.");
        }
    }

    private static BoardRoleSummaryBuildRecord CreateBuildRecord(
        Guid buildId, Guid? runId, DateTime startedUtc, BoardRoleSummaryBuildStatus status,
        int rangesDone = 0, int rangesTotal = 0, string? error = null)
        => new()
        {
            BuildId = buildId,
            MaintenanceRunId = runId,
            StartedUtc = ToPostgresTimestamp(startedUtc),
            EndedUtc = ToPostgresTimestamp(DateTime.UtcNow),
            Status = status,
            RangesDone = rangesDone,
            RangesTotal = rangesTotal,
            ErrorText = error
        };

    // Why: PostgreSQL timestamps have microsecond precision. Return the same values that history reads.
    private static DateTime ToPostgresTimestamp(DateTime utc) => new(utc.Ticks - utc.Ticks % 10, DateTimeKind.Utc);

    private static object BuildRecordParameters(BoardRoleSummaryBuildRecord record) => new
    {
        record.BuildId,
        record.MaintenanceRunId,
        record.StartedUtc,
        record.EndedUtc,
        Status = record.Status.ToString(),
        record.RoleRows,
        record.PresenceRows,
        record.RangesDone,
        record.RangesTotal,
        ErrorText = record.ErrorText?.Replace("\0", string.Empty, StringComparison.Ordinal)
    };

    private const string InsertBoardRoleSummaryBuildSql = """
        INSERT INTO board_role_summary_builds (
            build_id, maintenance_run_id, started_utc, ended_utc, status, role_rows, presence_rows, ranges_done, ranges_total, error_text
        ) VALUES (
            @BuildId, @MaintenanceRunId, @StartedUtc, @EndedUtc, @Status, @RoleRows, @PresenceRows, @RangesDone, @RangesTotal, @ErrorText
        )
        """;

    private const string SelectBoardRoleSummaryBuildSql = """
        SELECT build_id AS BuildId, maintenance_run_id AS MaintenanceRunId, started_utc AS StartedUtc, ended_utc AS EndedUtc,
            status AS Status, role_rows AS RoleRows, presence_rows AS PresenceRows, ranges_done AS RangesDone,
            ranges_total AS RangesTotal, error_text AS ErrorText
        FROM board_role_summary_builds
        """;

    private const string BoardRoleSummaryRangeBoundsSql = """
        WITH distinct_decks AS (
            SELECT DISTINCT deck_queue_id FROM sources WHERE deck_queue_id IS NOT NULL
        ), numbered AS (
            SELECT deck_queue_id, ROW_NUMBER() OVER (ORDER BY deck_queue_id) AS deck_number FROM distinct_decks
        )
        SELECT deck_queue_id FROM numbered WHERE (deck_number - 1) % @DecksPerRange = 0 ORDER BY deck_queue_id;
        """;

    private const string CreateBoardRoleSummaryAccumulatorSql = """
        CREATE TEMP TABLE board_role_summary_accumulator (
            card_id INTEGER NOT NULL,
            board TEXT NOT NULL,
            category TEXT COLLATE "C" NULL,
            decks BIGINT NOT NULL
        ) ON COMMIT DROP;
        """;

    private const string NormalizeBoardRoleSummaryLabelsSql = $"""
        CREATE TEMP TABLE board_role_summary_labels ON COMMIT DROP AS
        WITH role_observations AS MATERIALIZED (
            SELECT DISTINCT category COLLATE "C" AS category FROM card_category_observations
        )
        {PostgresRoleLabelNormalizationSql}
        SELECT category AS raw_category, canonical_category COLLATE "C" AS category,
            DENSE_RANK() OVER (ORDER BY canonical_category COLLATE "C")::integer AS category_id
        FROM canonical_labels;
        ANALYZE pg_temp.board_role_summary_labels;
        """;

    private static string BuildBoardRoleSummaryRangeSql(bool hasUpperBound)
    {
        // Why: OFFSET 0 keeps each lateral fact read tied to the current source.
        var upperBound = hasUpperBound ? "AND deck_queue_id < @upper" : string.Empty;
        return $"""
            WITH linked_sources AS MATERIALIZED (
                SELECT id, deck_queue_id FROM sources WHERE deck_queue_id >= @lower {upperBound}
            )
            INSERT INTO pg_temp.board_role_summary_accumulator (card_id, board, category, decks)
            SELECT o.card_id, o.board, MIN(l.category), COUNT(DISTINCT s.deck_queue_id)
            FROM linked_sources s
            CROSS JOIN LATERAL (
                SELECT o.card_id, o.board, o.category
                FROM card_category_observations o
                WHERE o.source_id = s.id
                    AND EXISTS (
                        SELECT 1 FROM card_deck_totals t
                        WHERE t.source_id = s.id AND t.card_id = o.card_id AND t.board = o.board
                    )
                OFFSET 0
            ) o
            JOIN pg_temp.board_role_summary_labels l ON l.raw_category = o.category
            GROUP BY o.card_id, o.board, l.category_id
            UNION ALL
            SELECT t.card_id, t.board, NULL, COUNT(DISTINCT s.deck_queue_id)
            FROM linked_sources s
            CROSS JOIN LATERAL (
                SELECT t.card_id, t.board FROM card_deck_totals t
                WHERE t.source_id = s.id
                OFFSET 0
            ) t
            GROUP BY t.card_id, t.board;
            """;
    }

    private const string AccumulateBoardRoleArchiveSql = """
        INSERT INTO pg_temp.board_role_summary_accumulator (card_id, board, category, decks)
        SELECT card_id, board, canonical_category, included_deck_count
        FROM card_category_deck_archive WHERE included_deck_count > 0;
        """;

    private const string AccumulateBoardRolePresenceArchiveSql = """
        INSERT INTO pg_temp.board_role_summary_accumulator (card_id, board, category, decks)
        SELECT card_id, board, NULL, deck_count FROM card_deck_totals_archive WHERE deck_count > 0;
        """;

    // Why: Store rows for each card together. Scattered rows made production lookups read about one page per row.
    private const string WriteBoardRoleSummaryRolesSql = """
        INSERT INTO board_role_summary_roles (generation, card_id, board, category, decks)
        SELECT @buildId, card_id, board, category, SUM(decks)::bigint
        FROM pg_temp.board_role_summary_accumulator WHERE category IS NOT NULL
        GROUP BY card_id, board, category
        ORDER BY card_id, board, category;
        """;

    private const string WriteBoardRoleSummaryPresenceSql = """
        INSERT INTO board_role_summary_presence (generation, card_id, board, decks)
        SELECT @buildId, card_id, board, SUM(decks)::bigint
        FROM pg_temp.board_role_summary_accumulator WHERE category IS NULL
        GROUP BY card_id, board;
        """;

    private const string PublishBoardRoleSummaryPointerSql = """
        WITH previous AS MATERIALIZED (
            SELECT generation FROM board_role_summary_current WHERE singleton
        ), published AS (
            INSERT INTO board_role_summary_current (singleton, generation)
            VALUES (TRUE, @buildId)
            ON CONFLICT (singleton) DO UPDATE SET generation = EXCLUDED.generation
            RETURNING generation
        )
        SELECT previous.generation FROM published CROSS JOIN previous;
        """;
}
