using System.Data.Common;
using Dapper;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Storage;
using Npgsql;

namespace DeckFlow.Core.Tests.Knowledge;

public sealed class BoardRoleSummaryPostgresTests
{
    private static readonly BoardRoleSummaryBuildOptions OneDeckPerRange = new()
    {
        DecksPerRange = 1,
        RangeTimeoutSeconds = 20,
        PublishTimeoutSeconds = 40
    };

    [CreatorSuppressionPostgresFact]
    public Task InvalidOptions_ReleaseReservationAndRecordFailure()
        => BoardCategoryRoleLookupTests.WithPostgresAsync(async info =>
        {
            var repository = new CategoryKnowledgeRepository(info);
            await using var handle = await ReserveAsync(repository);
            var runId = Guid.NewGuid();
            var outcome = await repository.RunBoardRoleSummaryBuildAsync(handle, runId, OneDeckPerRange with { DecksPerRange = 0 });

            var record = Assert.IsType<BoardRoleSummaryBuildRecord>(outcome.Record);
            Assert.Equal(handle.BuildId, record.BuildId);
            Assert.Equal((Guid?)runId, record.MaintenanceRunId);
            Assert.Equal(BoardRoleSummaryBuildStatus.Failed, record.Status);
            Assert.Contains(nameof(BoardRoleSummaryBuildOptions.DecksPerRange), record.ErrorText);
            Assert.Equal(record, Assert.Single(await repository.GetRecentBoardRoleSummaryBuildsAsync(10)));
            await using var nextHandle = await ReserveAsync(repository);
        });

    [CreatorSuppressionPostgresFact]
    public Task FailedAndCancelledRange_PreservePreviousGeneration()
        => BoardCategoryRoleLookupTests.WithPostgresAsync(async info =>
        {
            var repository = new CategoryKnowledgeRepository(info);
            await using var connection = await CreateFixtureAsync(info, repository);
            var previous = await BoardCategoryRoleLookupTests.RebuildAsync(repository);

            await using var failedHandle = await ReserveAsync(repository);
            var failedRun = Guid.NewGuid();
            var failed = await repository.RunBoardRoleSummaryBuildAsync(failedHandle, failedRun, OneDeckPerRange, (progress, _) =>
                progress is { Phase: "Accumulate deck range", RangesDone: 1 }
                    ? throw new InvalidOperationException("Injected second-range failure")
                    : Task.CompletedTask);

            var failureRecord = Assert.IsType<BoardRoleSummaryBuildRecord>(failed.Record);
            Assert.Equal(BoardRoleSummaryBuildStatus.Failed, failureRecord.Status);
            Assert.Equal(failedHandle.BuildId, failureRecord.BuildId);
            Assert.Equal((Guid?)failedRun, failureRecord.MaintenanceRunId);
            Assert.Equal("Injected second-range failure", failureRecord.ErrorText);
            Assert.Equal((1, 2), (failureRecord.RangesDone, failureRecord.RangesTotal));
            Assert.False(await repository.HasSucceededBoardRoleSummaryBuildAsync(failedRun));
            await AssertOnlyGenerationAsync(connection, previous);

            await using var cancelledHandle = await ReserveAsync(repository);
            using var cancellation = new CancellationTokenSource();
            var cancelled = await repository.RunBoardRoleSummaryBuildAsync(
                cancelledHandle, null, OneDeckPerRange, (progress, _) =>
                {
                    if (progress is { Phase: "Accumulate deck range", RangesDone: 1 })
                    {
                        cancellation.Cancel();
                    }

                    return Task.CompletedTask;
                },
                cancellation.Token);

            var cancelRecord = Assert.IsType<BoardRoleSummaryBuildRecord>(cancelled.Record);
            Assert.Equal(BoardRoleSummaryBuildStatus.Cancelled, cancelRecord.Status);
            Assert.Equal(cancelledHandle.BuildId, cancelRecord.BuildId);
            Assert.Equal((1, 2), (cancelRecord.RangesDone, cancelRecord.RangesTotal));
            await AssertOnlyGenerationAsync(connection, previous);
            Assert.Equal(new BoardCategoryRole("draw", 2, 2), await ReadDrawAsync(repository));
            Assert.Equal(3, (await repository.GetRecentBoardRoleSummaryBuildsAsync(10)).Count);
        });

    [CreatorSuppressionPostgresFact]
    public Task FailedLabelNormalization_PreservesPreviousGenerationAndAllowsRebuild()
        => BoardCategoryRoleLookupTests.WithPostgresAsync(async info =>
        {
            var repository = new CategoryKnowledgeRepository(info);
            await using var connection = await CreateFixtureAsync(info, repository);
            var previous = await BoardCategoryRoleLookupTests.RebuildAsync(repository);

            await using var failedHandle = await ReserveAsync(repository);
            var failed = await repository.RunBoardRoleSummaryBuildAsync(failedHandle, null, OneDeckPerRange, (progress, _) =>
                progress.Phase == "Normalize labels"
                    ? throw new InvalidOperationException("Injected label normalization heartbeat failure")
                    : Task.CompletedTask);

            var failureRecord = Assert.IsType<BoardRoleSummaryBuildRecord>(failed.Record);
            Assert.Equal(BoardRoleSummaryBuildStatus.Failed, failureRecord.Status);
            Assert.Equal("Injected label normalization heartbeat failure", failureRecord.ErrorText);
            Assert.Contains(failureRecord, await repository.GetRecentBoardRoleSummaryBuildsAsync(10));
            await AssertOnlyGenerationAsync(connection, previous);

            var rebuilt = await BoardCategoryRoleLookupTests.RebuildAsync(repository);
            Assert.NotEqual(previous.BuildId, rebuilt.BuildId);
            await AssertOnlyGenerationAsync(connection, rebuilt);
        });

    [CreatorSuppressionPostgresFact]
    public Task Rebuild_DisablesNestedLoopsForDeckRangesAndRestoresForArchive()
        => BoardCategoryRoleLookupTests.WithPostgresAsync(async info =>
        {
            var repository = new CategoryKnowledgeRepository(info);
            await using var connection = await CreateFixtureAsync(info, repository);
            await using var handle = await ReserveAsync(repository);
            var plannerSettings = new List<(string Phase, string Setting)>();

            var outcome = await repository.RunBoardRoleSummaryBuildAsync(
                handle, null, OneDeckPerRange, async (progress, cancellationToken) =>
                {
                    if (progress.Phase is "Accumulate deck range" or "Accumulate archived roles")
                    {
                        var setting = await handle.Connection.QuerySingleAsync<string>(new CommandDefinition(
                            "SHOW enable_nestloop;", transaction: handle.Transaction, cancellationToken: cancellationToken));
                        plannerSettings.Add((progress.Phase, setting));
                    }
                });

            var record = Assert.IsType<BoardRoleSummaryBuildRecord>(outcome.Record);
            Assert.Equal(BoardRoleSummaryBuildStatus.Succeeded, record.Status);
            Assert.Equal(new[]
            {
                ("Accumulate deck range", "off"),
                ("Accumulate deck range", "off"),
                ("Accumulate archived roles", "on")
            }, plannerSettings);
        });

    [CreatorSuppressionPostgresFact]
    public Task Rebuild_PreservesDisabledNestedLoopsForArchive()
        => BoardCategoryRoleLookupTests.WithPostgresAsync(async info =>
        {
            var repository = new CategoryKnowledgeRepository(info);
            await using var connection = await CreateFixtureAsync(info, repository);
            await using var handle = await ReserveAsync(repository);
            await handle.Connection.ExecuteAsync(
                "SELECT set_config('enable_nestloop','off',false);", transaction: handle.Transaction);
            var plannerSettings = new List<(string Phase, string Setting)>();

            var outcome = await repository.RunBoardRoleSummaryBuildAsync(
                handle, null, OneDeckPerRange, async (progress, cancellationToken) =>
                {
                    if (progress.Phase is "Accumulate deck range" or "Accumulate archived roles")
                    {
                        var setting = await handle.Connection.QuerySingleAsync<string>(new CommandDefinition(
                            "SHOW enable_nestloop;", transaction: handle.Transaction, cancellationToken: cancellationToken));
                        plannerSettings.Add((progress.Phase, setting));
                    }
                });

            var record = Assert.IsType<BoardRoleSummaryBuildRecord>(outcome.Record);
            Assert.Equal(BoardRoleSummaryBuildStatus.Succeeded, record.Status);
            Assert.Equal(new[]
            {
                ("Accumulate deck range", "off"),
                ("Accumulate deck range", "off"),
                ("Accumulate archived roles", "off")
            }, plannerSettings);
        });

    [CreatorSuppressionPostgresFact]
    public Task Rebuild_ReadsOnlyTheRangesOwnDeckRows()
        => BoardCategoryRoleLookupTests.WithPostgresAsync(async info =>
        {
            const int smallDeckRows = 3;
            const int largeDeckRows = 3000;
            const int maxRangeReads = 4 * smallDeckRows;
            var repository = new CategoryKnowledgeRepository(info);
            await using var connection = await CreateFixtureAsync(info, repository);
            await SeedDeckAsync(connection, 3);
            await connection.ExecuteAsync("""
                INSERT INTO cards (id, normalized_card_name, display_name)
                SELECT id, 'card ' || id, 'Card ' || id
                FROM generate_series(2, @smallDeckRows + 2 * @largeDeckRows - 2) AS generated(id);

                WITH added_totals AS (
                    INSERT INTO card_deck_totals (source_id, card_id, board, deck_count, last_seen_utc)
                    SELECT CASE
                        WHEN id <= @smallDeckRows THEN 2
                        WHEN id < @smallDeckRows + @largeDeckRows THEN 1
                        ELSE 3
                    END, id, 'mainboard', 1, '2026-12-12'
                    FROM cards WHERE id > 1
                    RETURNING source_id, card_id, board, deck_count, last_seen_utc
                )
                INSERT INTO card_category_observations (source_id, card_id, card_name, category, board, deck_count, count, last_seen_utc)
                SELECT t.source_id, t.card_id, c.display_name, 'Draw', t.board, t.deck_count, 1, t.last_seen_utc
                FROM added_totals t JOIN cards c ON c.id = t.card_id;
                """, new { smallDeckRows, largeDeckRows });

            await using var handle = await ReserveAsync(repository);
            // Why: Expose index access on small tables. Transaction-local tuple reads count heap visits from both scan types.
            // Large decks on either side of source 2 expose unbounded scans in either index direction.
            await handle.Connection.ExecuteAsync("SET LOCAL enable_seqscan = off;", transaction: handle.Transaction);
            var rangeReads = new List<Dictionary<string, long>>();
            var outcome = await repository.RunBoardRoleSummaryBuildAsync(
                handle, null, OneDeckPerRange, async (progress, cancellationToken) =>
                {
                    if (progress.Phase == "Accumulate deck range" && progress.RangesDone is 1 or 2)
                    {
                        var reads = await handle.Connection.QueryAsync<(string TableName, long RowsRead)>(new CommandDefinition("""
                            SELECT relname::text, COALESCE(seq_tup_read, 0) + COALESCE(idx_tup_fetch, 0)
                            FROM pg_stat_xact_user_tables
                            WHERE schemaname = current_schema()
                              AND relname IN ('card_deck_totals', 'card_category_observations');
                            """, transaction: handle.Transaction, cancellationToken: cancellationToken));
                        rangeReads.Add(reads.ToDictionary(row => row.TableName, row => row.RowsRead));
                    }
                });

            var record = Assert.IsType<BoardRoleSummaryBuildRecord>(outcome.Record);
            Assert.Equal(BoardRoleSummaryBuildStatus.Succeeded, record.Status);
            Assert.Equal(new BoardCategoryRole("draw", 3, 3), await ReadDrawAsync(repository));
            Assert.Equal(2, rangeReads.Count);
            Assert.All(new[] { "card_deck_totals", "card_category_observations" }, table =>
            {
                var rowsRead = rangeReads[1][table] - rangeReads[0][table];
                Assert.True(rowsRead <= maxRangeReads,
                    $"Deck 2 range read {rowsRead} rows from {table}, exceeding the limit of {maxRangeReads}.");
            });
        });

    [CreatorSuppressionPostgresFact]
    public Task Publishing_KeepsOldLookupVisibleUntilCommit_AndSuccessSurvivesFailureResolution()
        => BoardCategoryRoleLookupTests.WithPostgresAsync(async info =>
        {
            var repository = new CategoryKnowledgeRepository(info);
            await using var connection = await CreateFixtureAsync(info, repository);
            var previous = await BoardCategoryRoleLookupTests.RebuildAsync(repository);
            Assert.Equal(new BoardCategoryRole("draw", 2, 2), await ReadDrawAsync(repository));
            await SeedDeckAsync(connection, 3);

            await using var handle = await ReserveAsync(repository);
            var runId = Guid.NewGuid();
            var observed = new List<BoardRoleSummaryBuildProgress>();
            var outcome = await repository.RunBoardRoleSummaryBuildAsync(handle, runId, OneDeckPerRange, async (progress, _) =>
            {
                observed.Add(progress);
                if (progress.Phase == "Commit generation")
                {
                    // Why: the writer has moved the pointer and deleted the old rows inside its uncommitted transaction.
                    await AssertOnlyGenerationAsync(connection, previous);
                    Assert.Equal(new BoardCategoryRole("draw", 2, 2), await ReadDrawAsync(repository));
                    Assert.False(await repository.HasSucceededBoardRoleSummaryBuildAsync(runId));
                }
            });

            var current = Assert.IsType<BoardRoleSummaryBuildRecord>(outcome.Record);
            Assert.Equal(BoardRoleSummaryBuildStatus.Succeeded, current.Status);
            Assert.Equal(handle.BuildId, current.BuildId);
            Assert.Equal((Guid?)runId, current.MaintenanceRunId);
            Assert.Equal((3, 3), (current.RangesDone, current.RangesTotal));
            await AssertOnlyGenerationAsync(connection, current);
            Assert.Equal(new BoardCategoryRole("draw", 3, 3), await ReadDrawAsync(repository));
            Assert.Equal(new[] { 0, 1, 2 }, observed.Where(p => p.Phase == "Accumulate deck range").Select(p => p.RangesDone));
            Assert.All(observed.Take(6).Where(p => p.Phase != "Normalize labels"), p => Assert.Equal(20, p.CommandTimeoutSeconds));
            Assert.Equal(40, observed[2].CommandTimeoutSeconds);
            Assert.Equal((0, 3), (observed[2].RangesDone, observed[2].RangesTotal));
            Assert.All(observed.Skip(6), p =>
            {
                Assert.Equal(40, p.CommandTimeoutSeconds);
                Assert.Equal((3, 3), (p.RangesDone, p.RangesTotal));
            });
            Assert.Equal(new[]
            {
                "Discover deck ranges", "Create accumulator", "Normalize labels",
                "Accumulate deck range", "Accumulate deck range", "Accumulate deck range",
                "Accumulate archived roles", "Accumulate archived presence", "Write generation roles", "Write generation presence",
                "Publish generation pointer", "Delete previous roles", "Delete previous presence", "Record successful build", "Commit generation"
            }, observed.Select(p => p.Phase));

            var resolved = await repository.ResolveBoardRoleSummaryBuildForTestsAsync(current with
            {
                Status = BoardRoleSummaryBuildStatus.Failed,
                ErrorText = "Simulated lost response after commit"
            });
            Assert.Equal(current, resolved.Record);
            Assert.True(await repository.HasSucceededBoardRoleSummaryBuildAsync(runId));
            Assert.Equal((DateTime?)current.EndedUtc, await repository.GetLatestSucceededBoardRoleSummaryBuildEndUtcAsync());
            Assert.Equal(current, Assert.Single(await repository.GetRecentBoardRoleSummaryBuildsAsync(1)));
        });

    [CreatorSuppressionPostgresFact]
    public Task LatestNonRejectedBuild_SkipsNewerRefusal()
        => BoardCategoryRoleLookupTests.WithPostgresAsync(async info =>
        {
            var repository = new CategoryKnowledgeRepository(info);
            await using var connection = await CreateFixtureAsync(info, repository);
            Assert.Null(await repository.GetLatestNonRejectedBoardRoleSummaryBuildAsync());

            await using var pending = await ReserveAsync(repository);
            var cancellation = await repository.CancelBoardRoleSummaryBuildAsync(pending, Guid.NewGuid());
            var cancelled = Assert.IsType<BoardRoleSummaryBuildRecord>(cancellation.Record);

            Guid rejectedBuildId;
            await using (var transaction = await connection.BeginTransactionAsync())
            {
                rejectedBuildId = await repository.RecordRejectedBoardRoleSummaryBuildAsync(transaction, Guid.NewGuid(), "Rebuild refused.");
                await transaction.CommitAsync();
            }

            var recent = await repository.GetRecentBoardRoleSummaryBuildsAsync(2);
            Assert.Equal(new[] { rejectedBuildId, cancelled.BuildId }, recent.Select(build => build.BuildId));
            Assert.Equal(cancelled, await repository.GetLatestNonRejectedBoardRoleSummaryBuildAsync());
        });

    [CreatorSuppressionPostgresFact]
    public Task ReservedSnapshot_ExcludesSourcesCommittedBeforeAndAfterQuantileDiscovery()
        => BoardCategoryRoleLookupTests.WithPostgresAsync(async info =>
        {
            var repository = new CategoryKnowledgeRepository(info);
            await using var connection = await CreateFixtureAsync(info, repository);
            await using var handle = await ReserveAsync(repository);
            // Why: the advisory-lock SELECT already fixed the snapshot, before the worker runs quantiles.
            await SeedDeckAsync(connection, 3);
            var insertedAfterQuantiles = false;
            var outcome = await repository.RunBoardRoleSummaryBuildAsync(handle, null, OneDeckPerRange, async (progress, _) =>
            {
                if (progress is { Phase: "Accumulate deck range", RangesDone: 0 })
                {
                    Assert.Equal(2, progress.RangesTotal);
                    await SeedDeckAsync(connection, 4);
                    insertedAfterQuantiles = true;
                }
            });

            Assert.True(insertedAfterQuantiles);
            Assert.Equal(BoardRoleSummaryBuildStatus.Succeeded, Assert.IsType<BoardRoleSummaryBuildRecord>(outcome.Record).Status);
            Assert.Equal(new BoardCategoryRole("draw", 2, 2), await ReadDrawAsync(repository));

            await BoardCategoryRoleLookupTests.RebuildAsync(repository);
            Assert.Equal(new BoardCategoryRole("draw", 4, 4), await ReadDrawAsync(repository));
        });

    [CreatorSuppressionPostgresFact]
    public Task BusyReservation_RefusalIsAtomic_AndPredispatchStopReleasesLock()
        => BoardCategoryRoleLookupTests.WithPostgresAsync(async info =>
        {
            var repository = new CategoryKnowledgeRepository(info);
            var contender = new CategoryKnowledgeRepository(info);
            await using var connection = await CreateFixtureAsync(info, repository);
            await using (var holder = await ReserveAsync(repository))
            {
                Assert.Null(await contender.BeginBoardRoleSummaryBuildAsync());
            }

            await connection.ExecuteAsync("CREATE TABLE refused_maintenance_runs (run_id UUID PRIMARY KEY);");
            var refusedRunId = Guid.NewGuid();
            await using (var transaction = await connection.BeginTransactionAsync())
            {
                await connection.ExecuteAsync("INSERT INTO refused_maintenance_runs VALUES (@refusedRunId);", new { refusedRunId }, transaction);
                await repository.RecordRejectedBoardRoleSummaryBuildAsync(transaction, refusedRunId, "Another rebuild holds the lock.");
                await transaction.RollbackAsync();
            }

            Assert.Empty(await repository.GetRecentBoardRoleSummaryBuildsAsync(10));
            Assert.Equal(0, await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM refused_maintenance_runs;"));
            Guid rejectedBuildId;
            await using (var transaction = await connection.BeginTransactionAsync())
            {
                await connection.ExecuteAsync("INSERT INTO refused_maintenance_runs VALUES (@refusedRunId);", new { refusedRunId }, transaction);
                rejectedBuildId = await repository.RecordRejectedBoardRoleSummaryBuildAsync(transaction, refusedRunId,
                    "Another rebuild holds the lock.");
                await transaction.CommitAsync();
            }

            var rejection = Assert.Single(await repository.GetRecentBoardRoleSummaryBuildsAsync(10));
            Assert.Equal(rejectedBuildId, rejection.BuildId);
            Assert.Equal((Guid?)refusedRunId, rejection.MaintenanceRunId);
            Assert.Equal(BoardRoleSummaryBuildStatus.Rejected, rejection.Status);
            Assert.Equal(refusedRunId, await connection.QuerySingleAsync<Guid>("SELECT run_id FROM refused_maintenance_runs;"));
            Assert.False(await repository.HasSucceededBoardRoleSummaryBuildAsync(refusedRunId));

            await using var pending = await ReserveAsync(repository);
            var stoppedRunId = Guid.NewGuid();
            var cancel = await repository.CancelBoardRoleSummaryBuildAsync(pending, stoppedRunId);
            var cancelRecord = Assert.IsType<BoardRoleSummaryBuildRecord>(cancel.Record);
            Assert.Equal(BoardRoleSummaryBuildStatus.Cancelled, cancelRecord.Status);
            Assert.Equal((Guid?)stoppedRunId, cancelRecord.MaintenanceRunId);
            Assert.Equal((0, 0), (cancelRecord.RangesDone, cancelRecord.RangesTotal));
            Assert.Null(await repository.GetLatestSucceededBoardRoleSummaryBuildEndUtcAsync());
            await using var next = await ReserveAsync(contender);
        });

    [CreatorSuppressionPostgresFact]
    public Task PreSummarySchema_UpgradesIdempotentlyAndPreservesFacts()
        => BoardCategoryRoleLookupTests.WithPostgresAsync(async info =>
        {
            var before = new CategoryKnowledgeRepository(info);
            await using var connection = await CreateFixtureAsync(info, before);
            await connection.ExecuteAsync("""
                DROP TABLE board_role_summary_current, board_role_summary_roles,
                    board_role_summary_presence, board_role_summary_builds;
                """);

            // Why: a new connection string exercises schema initialization rather than its process-local ready cache.
            var builder = new NpgsqlConnectionStringBuilder(info.ConnectionString) { ApplicationName = "board-role-schema-upgrade" };
            var upgraded = new CategoryKnowledgeRepository(info with { ConnectionString = builder.ConnectionString });
            await upgraded.EnsureSchemaAsync();
            builder.ApplicationName = "board-role-schema-reapply";
            var reapplied = new CategoryKnowledgeRepository(info with { ConnectionString = builder.ConnectionString });
            await reapplied.EnsureSchemaAsync();
            Assert.Empty(await upgraded.GetRecentBoardRoleSummaryBuildsAsync(10));
            var withoutBuild = await upgraded.GetBoardRolesForNamesAsync(["Sol Ring"], "mainboard");
            Assert.Empty(withoutBuild["Sol Ring"]);

            var record = await BoardCategoryRoleLookupTests.RebuildAsync(upgraded);
            await AssertOnlyGenerationAsync(connection, record);
            Assert.Equal(new BoardCategoryRole("draw", 2, 2), await ReadDrawAsync(upgraded));
        });

    [CreatorSuppressionPostgresFact]
    public Task Rebuild_StoresRoleRowsInCardBoardCategoryOrder()
        => BoardCategoryRoleLookupTests.WithPostgresAsync(async info =>
        {
            var repository = new CategoryKnowledgeRepository(info);
            await using var connection = await CreateFixtureAsync(info, repository);
            await connection.ExecuteAsync("""
                INSERT INTO cards (id, normalized_card_name, display_name)
                SELECT id, 'fixture card ' || id, 'Fixture Card ' || id
                FROM generate_series(2, 201) AS cards(id);

                INSERT INTO card_deck_totals (source_id, card_id, board, deck_count, last_seen_utc)
                SELECT 1, id, board, 1, '2026-12-12'
                FROM generate_series(2, 201) AS cards(id)
                CROSS JOIN (VALUES ('mainboard'), ('maybeboard')) AS boards(board);

                INSERT INTO card_category_observations
                    (source_id, card_id, card_name, category, board, deck_count, count, last_seen_utc)
                SELECT 1, id, 'Fixture Card ' || id, category, board, 1, 1, '2026-12-12'
                FROM generate_series(2, 201) AS cards(id)
                CROSS JOIN (VALUES ('mainboard'), ('maybeboard')) AS boards(board)
                CROSS JOIN (VALUES ('Draw'), ('Removal')) AS categories(category)
                ORDER BY id DESC;
                """);

            await BoardCategoryRoleLookupTests.RebuildAsync(repository);

            // Why: scattered role rows made production lookups read about one page per row.
            var physical = (await connection.QueryAsync<(int CardId, string Board, string Category)>("""
                SELECT card_id, board, category FROM board_role_summary_roles ORDER BY ctid;
                """)).ToArray();
            var expected = (await connection.QueryAsync<(int CardId, string Board, string Category)>("""
                SELECT card_id, board, category FROM board_role_summary_roles ORDER BY card_id, board, category;
                """)).ToArray();

            Assert.Equal(801, physical.Length);
            Assert.Equal(expected, physical);
        });

    [CreatorSuppressionPostgresFact]
    public Task CategoryDeckCounts_UsePublishedCountsUntilNextRebuild()
        => BoardCategoryRoleLookupTests.WithPostgresAsync(async info =>
        {
            var repository = new CategoryKnowledgeRepository(info);
            await using var connection = await CreateFixtureAsync(info, repository);
            await connection.ExecuteAsync("""
                INSERT INTO card_deck_totals (source_id, card_id, board, deck_count, last_seen_utc)
                VALUES (1, 1, 'maybeboard', 1, '2026-12-12');
                INSERT INTO card_category_observations
                    (source_id, card_id, card_name, category, board, deck_count, count, last_seen_utc)
                VALUES
                    (1, 1, 'Sol Ring', 'card draw', 'mainboard', 1, 1, '2026-12-12'),
                    (1, 1, 'Sol Ring', 'Draw', 'maybeboard', 1, 1, '2026-12-12'),
                    (1, 1, 'Sol Ring', 'Removal', 'maybeboard', 1, 1, '2026-12-12'),
                    (1, 1, 'Sol Ring', 'Artifact', 'mainboard', 1, 1, '2026-12-12'),
                    (1, 1, 'Sol Ring', 'junk123', 'mainboard', 1, 1, '2026-12-12');
                INSERT INTO card_category_deck_archive
                    (card_id, canonical_category, board, included_deck_count, fallback_deck_count, included_label_rows)
                VALUES (1, 'draw', 'mainboard', 2, 2, 2);
                INSERT INTO card_deck_totals_archive (card_id, board, deck_count)
                VALUES (1, 'mainboard', 2);
                """);

            await BoardCategoryRoleLookupTests.RebuildAsync(repository);

            var live = await repository.GetLiveCategoryDeckCountsForTestsAsync("Sol Ring");
            var published = await repository.GetCategoryDeckCountsAsync("SOL RING");
            Assert.Equal(live.OrderBy(row => row.Key), published.OrderBy(row => row.Key));
            Assert.Equal(2, published.Count);
            Assert.Equal(5, published["draw"]);
            Assert.Equal(1, published["removal"]);

            await SeedDeckAsync(connection, 3);
            var updatedLive = await repository.GetLiveCategoryDeckCountsForTestsAsync("Sol Ring");
            Assert.Equal(6, updatedLive["draw"]);
            Assert.Equal(published.OrderBy(row => row.Key),
                (await repository.GetCategoryDeckCountsAsync("Sol Ring")).OrderBy(row => row.Key));

            await BoardCategoryRoleLookupTests.RebuildAsync(repository);

            var updatedPublished = await repository.GetCategoryDeckCountsAsync("Sol Ring");
            Assert.Equal(updatedLive.OrderBy(row => row.Key), updatedPublished.OrderBy(row => row.Key));
        });

    [CreatorSuppressionPostgresFact]
    public Task CategoryDeckCounts_FallBackWhenPublishedRowsAreMissing()
        => BoardCategoryRoleLookupTests.WithPostgresAsync(async info =>
        {
            var repository = new CategoryKnowledgeRepository(info);
            await using var connection = await CreateFixtureAsync(info, repository);
            var withoutGeneration = await repository.GetCategoryDeckCountsAsync("Sol Ring");
            Assert.Equal(new KeyValuePair<string, int>("draw", 2), Assert.Single(withoutGeneration));

            await connection.ExecuteAsync("""
                INSERT INTO cards (id, normalized_card_name, display_name)
                VALUES (2, 'arcane signet', 'Arcane Signet');
                INSERT INTO card_deck_totals (source_id, card_id, board, deck_count, last_seen_utc)
                VALUES (1, 2, 'mainboard', 1, '2026-12-12');
                INSERT INTO card_category_observations
                    (source_id, card_id, card_name, category, board, deck_count, count, last_seen_utc)
                VALUES (1, 2, 'Arcane Signet', 'Artifact', 'mainboard', 1, 1, '2026-12-12');
                """);

            await BoardCategoryRoleLookupTests.RebuildAsync(repository);

            Assert.Equal(0L, await connection.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM board_role_summary_roles WHERE card_id = 2;"));

            var live = await repository.GetLiveCategoryDeckCountsForTestsAsync("Arcane Signet");
            var genericOnly = await repository.GetCategoryDeckCountsAsync("Arcane Signet");
            Assert.Equal(new KeyValuePair<string, int>("artifact", 1), Assert.Single(genericOnly));
            Assert.Equal(Assert.Single(live), Assert.Single(genericOnly));
            Assert.Empty(await repository.GetCategoryDeckCountsAsync("Missing Card"));
        });

    [CreatorSuppressionPostgresFact]
    public Task CardDeckTotals_UsePublishedBoardsUntilTheNextRebuild()
        => BoardCategoryRoleLookupTests.WithPostgresAsync(async info =>
        {
            var repository = new CategoryKnowledgeRepository(info);
            await using var connection = await CreateFixtureAsync(info, repository);
            await connection.ExecuteAsync("""
                INSERT INTO card_deck_totals (source_id, card_id, board, deck_count, last_seen_utc)
                VALUES (1, 1, 'maybeboard', 1, '2026-12-12');
                INSERT INTO card_deck_totals_archive (card_id, board, deck_count)
                VALUES (1, 'mainboard', 2);
                """);

            await BoardCategoryRoleLookupTests.RebuildAsync(repository);

            var live = await repository.GetLiveCardDeckTotalsForTestsAsync("Sol Ring");
            var published = await repository.GetCardDeckTotalsAsync("SOL RING");
            Assert.Equal(5, published.TotalDeckCount);
            Assert.Equal(live.TotalDeckCount, published.TotalDeckCount);
            Assert.Equal(live.BoardDeckCounts.OrderBy(row => row.Key), published.BoardDeckCounts.OrderBy(row => row.Key));
            Assert.Equal(4, published.BoardDeckCounts["MAINBOARD"]);
            Assert.Equal(1, published.BoardDeckCounts["maybeboard"]);

            var liveMain = await repository.GetLiveCardDeckTotalsForTestsAsync("Sol Ring", " MAINBOARD ");
            var publishedMain = await repository.GetCardDeckTotalsAsync("Sol Ring", "mainboard");
            var normalizedFilter = await repository.GetCardDeckTotalsAsync("Sol Ring", " MAINBOARD ");
            Assert.Equal(4, publishedMain.TotalDeckCount);
            Assert.Equal(liveMain.TotalDeckCount, normalizedFilter.TotalDeckCount);
            Assert.Equal(Assert.Single(liveMain.BoardDeckCounts), Assert.Single(publishedMain.BoardDeckCounts));
            Assert.Equal(Assert.Single(publishedMain.BoardDeckCounts), Assert.Single(normalizedFilter.BoardDeckCounts));

            await SeedDeckAsync(connection, 3);
            await connection.ExecuteAsync("""
                INSERT INTO card_deck_totals (source_id, card_id, board, deck_count, last_seen_utc)
                VALUES (3, 1, 'sideboard', 1, '2026-12-12');
                """);

            var liveSide = await repository.GetLiveCardDeckTotalsForTestsAsync("Sol Ring", "sideboard");
            Assert.Equal(1, liveSide.TotalDeckCount);
            var publishedSide = await repository.GetCardDeckTotalsAsync("Sol Ring", "sideboard");
            Assert.Equal(0, publishedSide.TotalDeckCount);
            Assert.Empty(publishedSide.BoardDeckCounts);

            var stale = await repository.GetCardDeckTotalsAsync("Sol Ring");
            Assert.Equal(published.TotalDeckCount, stale.TotalDeckCount);
            Assert.Equal(published.BoardDeckCounts.OrderBy(row => row.Key), stale.BoardDeckCounts.OrderBy(row => row.Key));

            await BoardCategoryRoleLookupTests.RebuildAsync(repository);

            var updatedLive = await repository.GetLiveCardDeckTotalsForTestsAsync("Sol Ring");
            var updatedPublished = await repository.GetCardDeckTotalsAsync("Sol Ring");
            Assert.Equal(7, updatedPublished.TotalDeckCount);
            Assert.Equal(updatedLive.TotalDeckCount, updatedPublished.TotalDeckCount);
            Assert.Equal(updatedLive.BoardDeckCounts.OrderBy(row => row.Key), updatedPublished.BoardDeckCounts.OrderBy(row => row.Key));
        });

    [CreatorSuppressionPostgresFact]
    public Task CardDeckTotals_FallBackWhenPublishedRowsAreMissing()
        => BoardCategoryRoleLookupTests.WithPostgresAsync(async info =>
        {
            var repository = new CategoryKnowledgeRepository(info);
            await using var connection = await CreateFixtureAsync(info, repository);
            var withoutGeneration = await repository.GetCardDeckTotalsAsync("Sol Ring");
            Assert.Equal(2, withoutGeneration.TotalDeckCount);
            Assert.Equal(new KeyValuePair<string, int>("mainboard", 2), Assert.Single(withoutGeneration.BoardDeckCounts));

            await BoardCategoryRoleLookupTests.RebuildAsync(repository);

            await connection.ExecuteAsync("""
                INSERT INTO cards (id, normalized_card_name, display_name)
                VALUES (2, 'arcane signet', 'Arcane Signet');
                INSERT INTO card_deck_totals (source_id, card_id, board, deck_count, last_seen_utc)
                VALUES (1, 2, 'mainboard', 1, '2026-12-12'),
                       (2, 2, 'maybeboard', 1, '2026-12-12');
                """);

            var added = await repository.GetCardDeckTotalsAsync("Arcane Signet");
            Assert.Equal(2, added.TotalDeckCount);
            Assert.Equal(2, added.BoardDeckCounts.Count);
            var addedMain = await repository.GetCardDeckTotalsAsync("Arcane Signet", " MAINBOARD ");
            Assert.Equal(1, addedMain.TotalDeckCount);
            Assert.Equal(new KeyValuePair<string, int>("mainboard", 1), Assert.Single(addedMain.BoardDeckCounts));

            var unknown = await repository.GetCardDeckTotalsAsync("Missing Card");
            Assert.Equal(0, unknown.TotalDeckCount);
            Assert.Empty(unknown.BoardDeckCounts);
        });

    private static async Task<DbConnection> CreateFixtureAsync(RelationalDatabaseConnection info, CategoryKnowledgeRepository repository)
    {
        await repository.EnsureSchemaAsync();
        var connection = info.CreateConnection();
        try
        {
            await connection.OpenAsync();
            await connection.ExecuteAsync("INSERT INTO cards (id, normalized_card_name, display_name) VALUES (1, 'sol ring', 'Sol Ring');");
            await SeedDeckAsync(connection, 1);
            await SeedDeckAsync(connection, 2);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static Task SeedDeckAsync(DbConnection connection, int id)
        => connection.ExecuteAsync("""
            INSERT INTO deck_queue (id, deck_id, inserted_utc, processed) VALUES (@id, CAST(@id AS TEXT), '2026-12-12', 1);
            INSERT INTO sources (id, source, deck_queue_id) VALUES (@id, 'archidekt_live:' || CAST(@id AS TEXT), @id);
            INSERT INTO card_deck_totals (source_id, card_id, board, deck_count, last_seen_utc)
                VALUES (@id, 1, 'mainboard', 1, '2026-12-12');
            INSERT INTO card_category_observations (source_id, card_id, card_name, category, board, deck_count, count, last_seen_utc)
                VALUES (@id, 1, 'Sol Ring', 'Draw', 'mainboard', 1, 1, '2026-12-12');
            """, new { id });

    private static async Task<BoardRoleSummaryBuildHandle> ReserveAsync(CategoryKnowledgeRepository repository)
        => Assert.IsType<BoardRoleSummaryBuildHandle>(await repository.BeginBoardRoleSummaryBuildAsync());

    private static async Task<BoardCategoryRole> ReadDrawAsync(CategoryKnowledgeRepository repository)
    {
        var roles = await repository.GetBoardRolesForNamesAsync(["Sol Ring"], "mainboard",
            CategoryLookupOptions.CutLabMeaningful with { MinimumDistinctDecks = 1, MinimumRoleShare = 0 });
        return Assert.Single(roles["Sol Ring"]);
    }

    private static async Task AssertOnlyGenerationAsync(DbConnection connection, BoardRoleSummaryBuildRecord expected)
    {
        Assert.Equal(expected.BuildId, await connection.QuerySingleAsync<Guid>("SELECT generation FROM board_role_summary_current;"));
        Assert.Equal(expected.BuildId, await connection.QuerySingleAsync<Guid>("SELECT DISTINCT generation FROM board_role_summary_roles;"));
        Assert.Equal(expected.BuildId, await connection.QuerySingleAsync<Guid>("SELECT DISTINCT generation FROM board_role_summary_presence;"));
        Assert.Equal(expected.RoleRows, await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM board_role_summary_roles;"));
        Assert.Equal(expected.PresenceRows, await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM board_role_summary_presence;"));
    }
}
