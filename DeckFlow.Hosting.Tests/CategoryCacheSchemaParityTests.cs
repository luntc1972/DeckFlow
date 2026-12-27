using System.Globalization;
using Microsoft.Data.Sqlite;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Core.Reporting;

namespace DeckFlow.Core.Tests;

/// <summary>
/// RED until 26-02: pins normalized category-cache schema DDL and old-shape read/write parity.
/// </summary>
public sealed class CategoryCacheSchemaParityTests : IDisposable
{
    private readonly string _databasePath;
    private readonly string _tempDirectory;

    public CategoryCacheSchemaParityTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "DeckFlow.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
        _databasePath = Path.Combine(_tempDirectory, "category-knowledge.db");
    }

    [Fact]
    public async Task EnsureSchema_OnFreshSqlite_CreatesNullableSourceHarvestTimestamp()
    {
        await CreateRepository().EnsureSchemaAsync();

        await using var connection = await OpenConnectionAsync();
        Assert.Equal(1L, await QuerySingleInt64Async(connection, """
            SELECT COUNT(*) FROM pragma_table_info('sources')
            WHERE name = 'harvested_utc' AND type = 'TEXT' AND "notnull" = 0 AND dflt_value IS NULL;
            """));
    }

    [Fact]
    public async Task EnsureSchema_OnPopulatedSqlite_AddsSourceHarvestTimestampWithoutBackfill()
    {
        await using var connection = await OpenConnectionAsync();
        await ExecuteNonQueryAsync(connection, """
            CREATE TABLE sources (id INTEGER PRIMARY KEY, source TEXT NOT NULL, deck_queue_id INTEGER NULL);
            INSERT INTO sources VALUES (42, 'legacy:deck-1', NULL);
            CREATE TABLE card_deck_totals (
                source_id INTEGER NOT NULL, card_id INTEGER NOT NULL, board TEXT NOT NULL,
                deck_count INTEGER NOT NULL, last_seen_utc TEXT NOT NULL);
            INSERT INTO card_deck_totals VALUES (42, 7, 'mainboard', 12, '2025-01-02T03:04:05.0000000Z');
            """);

        await CreateRepository().EnsureSchemaAsync();

        Assert.Equal(1L, await QuerySingleInt64Async(connection, """
            SELECT COUNT(*) FROM sources s JOIN card_deck_totals t ON t.source_id = s.id
            WHERE s.id = 42 AND s.source = 'legacy:deck-1' AND s.harvested_utc IS NULL
              AND t.card_id = 7 AND t.board = 'mainboard' AND t.deck_count = 12
              AND t.last_seen_utc = '2025-01-02T03:04:05.0000000Z';
            """));
    }

    [Fact]
    public async Task PersistUrlImportDeckAsync_SkipsTokenEntries()
    {
        var repository = CreateRepository();
        DeckEntry[] entries =
        [
            new() { Name = "Sol Ring", NormalizedName = "sol ring", Quantity = 1, Board = "mainboard", Category = "Ramp" },
            new() { Name = "Treasure", NormalizedName = "treasure", Quantity = 1, Board = "mainboard", Category = "Ramp", IsNonDeckCard = true },
        ];

        await repository.PersistUrlImportDeckAsync("777", "archidekt_url:https://archidekt.com/decks/777", entries);

        await using var connection = await OpenConnectionAsync();
        Assert.Equal(1L, await QuerySingleInt64Async(connection, "SELECT COUNT(*) FROM card_category_observations WHERE card_name = 'Sol Ring';"));
        Assert.Equal(0L, await QuerySingleInt64Async(connection, "SELECT COUNT(*) FROM card_category_observations WHERE card_name = 'Treasure';"));
        Assert.Equal(0L, await QuerySingleInt64Async(connection, """
            SELECT COUNT(*) FROM card_deck_totals t JOIN cards c ON c.id = t.card_id WHERE c.normalized_card_name = 'treasure';
            """));
    }

    [Fact]
    public async Task FactWriters_OnSqlite_UseTheSameUtcTimestampForFactsAndSource()
    {
        var repository = CreateRepository();
        var observations = new[] { ("Sol Ring", "Ramp", "mainboard", 1, 1) };
        var totals = new[] { ("Sol Ring", "mainboard") };

        await repository.ReplaceSourceRowsAsync("replace-rows", [new CategoryKnowledgeRow("Ramp", "Sol Ring", 1, 1)]);
        await repository.PersistObservedCategoriesAsync("observe", "Sol Ring", ["Ramp"]);
        await repository.PersistUrlImportDeckAsync("777", "archidekt_url:https://archidekt.com/decks/777",
            [new DeckEntry { Name = "Sol Ring", NormalizedName = "sol ring", Quantity = 1, Board = "mainboard", Category = "Ramp" }]);
        await repository.PersistDeckCategoryBatchAsync("persist-batch", observations, totals);
        await repository.ReplaceDeckCategoryBatchAsync("replace-batch", observations, totals, contentHashWrite: null);
        await repository.PersistCardDeckTotalsAsync("totals", "Sol Ring");

        await using var connection = await OpenConnectionAsync();
        Assert.Equal(6L, await QuerySingleInt64Async(connection, "SELECT COUNT(*) FROM sources WHERE harvested_utc LIKE '____-__-__T__:__:__._______Z';"));
        Assert.Equal(5L, await QuerySingleInt64Async(connection, """
            SELECT COUNT(*) FROM card_category_observations o JOIN sources s ON s.id = o.source_id
            WHERE o.card_name = 'Sol Ring' AND o.last_seen_utc = s.harvested_utc;
            """));
        Assert.Equal(3L, await QuerySingleInt64Async(connection, """
            SELECT COUNT(*) FROM card_deck_totals t JOIN sources s ON s.id = t.source_id
            WHERE t.last_seen_utc = s.harvested_utc;
            """));
    }

    [Fact]
    public async Task BackfillSourceHarvestedUtcBatchAsync_OnSqlite_ContinuesAfterRestartAndSkipsStampedSources()
    {
        var repository = CreateRepository();
        await repository.EnsureSchemaAsync();
        await using var connection = await OpenConnectionAsync();
        await ExecuteNonQueryAsync(connection, """
            INSERT INTO sources (id, source, harvested_utc) VALUES
                (1, 'observation-latest', NULL), (2, 'no-facts', NULL), (3, 'total-latest', NULL),
                (4, 'already-stamped', '2024-01-01T00:00:00.0000000Z');
            INSERT INTO card_category_observations (source_id, card_id, card_name, category, count, last_seen_utc) VALUES
                (1, 7, 'Sol Ring', 'Ramp', 1, '2025-01-03T00:00:00.0000000Z'),
                (3, 7, 'Sol Ring', 'Ramp', 1, '2025-01-01T00:00:00.0000000Z'),
                (4, 7, 'Sol Ring', 'Ramp', 1, '2025-01-01T00:00:00.0000000Z');
            INSERT INTO card_deck_totals (source_id, card_id, deck_count, last_seen_utc) VALUES
                (1, 7, 1, '2025-01-02T00:00:00.0000000Z'), (3, 7, 1, '2025-01-04T00:00:00.0000000Z');
            """);

        Assert.Equal(((long?)1, 1), await repository.BackfillSourceHarvestedUtcBatchAsync(0, 1, default));
        Assert.Equal("2025-01-03T00:00:00.0000000Z", await QuerySingleStringAsync(connection, "SELECT harvested_utc FROM sources WHERE id = 1;"));
        Assert.Equal(1L, await QuerySingleInt64Async(connection, "SELECT COUNT(*) FROM sources WHERE id = 3 AND harvested_utc IS NULL;"));

        var restarted = CreateRepository();
        Assert.Equal(((long?)2, 0), await restarted.BackfillSourceHarvestedUtcBatchAsync(0, 1, default));
        Assert.Equal(((long?)3, 1), await restarted.BackfillSourceHarvestedUtcBatchAsync(2, 1, default));
        Assert.Equal("2025-01-04T00:00:00.0000000Z", await QuerySingleStringAsync(connection, "SELECT harvested_utc FROM sources WHERE id = 3;"));
        Assert.Equal("2024-01-01T00:00:00.0000000Z", await QuerySingleStringAsync(connection, "SELECT harvested_utc FROM sources WHERE id = 4;"));
        Assert.Equal(((long?)2, 0), await restarted.BackfillSourceHarvestedUtcBatchAsync(0, 10, default));
        Assert.Equal(((long?)null, 0), await restarted.BackfillSourceHarvestedUtcBatchAsync(2, 10, default));
    }

    /// <summary>Characterizes whether the SQLite backfill selects the newest instant across timestamp formats.</summary>
    [Theory]
    [InlineData("2025-01-01T10:00:00.0000000+00:00", "2025-01-01 11:00:00")]
    [InlineData("2025-01-01T10:00:00.0000000+00:00", "2025-01-01 11:00:00.25")]
    [InlineData("2025-01-01 10:00:00.25", "2025-01-01T11:00:00.0000000+00:00")]
    [InlineData("2025-01-01 10:00:00", "2025-01-01 10:00:00.25")]
    [InlineData("2025-01-01T10:00:00Z", "2025-01-01T10:00:00.2500000Z")]
    [InlineData("2025-01-01T10:00:00Z", "2025-01-01T10:00:00.2500000")]
    [InlineData("2025-01-01 10:00:00", "2025-01-01T11:00:00Z")]
    public async Task BackfillSourceHarvestedUtcBatchAsync_OnSqlite_ChoosesNewestMixedFormatInstant(
        string olderTimestamp, string newerTimestamp)
    {
        var repository = CreateRepository();
        await repository.EnsureSchemaAsync();
        await using var connection = await OpenConnectionAsync();
        await using var insert = connection.CreateCommand();
        insert.CommandText = """
            INSERT INTO sources (id, source) VALUES
                (1, 'observations-only'), (2, 'totals-only'),
                (3, 'observation-latest'), (4, 'total-latest');
            INSERT INTO card_category_observations (source_id, card_id, card_name, category, count, last_seen_utc) VALUES
                (1, 7, 'Sol Ring', 'Ramp', 1, @older), (1, 7, 'Sol Ring', 'Artifact', 1, @newer),
                (3, 7, 'Sol Ring', 'Ramp', 1, @newer), (4, 7, 'Sol Ring', 'Ramp', 1, @older);
            INSERT INTO card_deck_totals (source_id, card_id, deck_count, last_seen_utc) VALUES
                (2, 7, 1, @older), (2, 8, 1, @newer),
                (3, 7, 1, @older), (4, 7, 1, @newer);
            """;
        insert.Parameters.AddWithValue("@older", olderTimestamp);
        insert.Parameters.AddWithValue("@newer", newerTimestamp);
        await insert.ExecuteNonQueryAsync();

        Assert.Equal(((long?)4, 4), await repository.BackfillSourceHarvestedUtcBatchAsync(0, 10, default));

        await using var select = connection.CreateCommand();
        select.CommandText = "SELECT source, harvested_utc FROM sources ORDER BY id;";
        await using var reader = await select.ExecuteReaderAsync();
        var actual = new List<(string Source, DateTimeOffset HarvestedUtc)>();
        while (await reader.ReadAsync())
        {
            actual.Add((reader.GetString(0), DateTimeOffset.Parse(
                reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal)));
        }

        var expected = DateTimeOffset.Parse(newerTimestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
        Assert.Equal(4, actual.Count);
        Assert.All(actual, row => Assert.Equal((row.Source, expected), row));
    }

    [Fact]
    public async Task EnsureSchema_OnFreshSqlite_PerDeckTablesHaveNoIdAndUniqueGrain()
    {
        var repository = CreateRepository();

        await repository.EnsureSchemaAsync();
        await using var connection = await OpenConnectionAsync();

        var observationColumns = await QueryStringListAsync(connection, "SELECT name FROM pragma_table_info('card_category_observations');");
        Assert.DoesNotContain("id", observationColumns);
        var totalColumns = await QueryStringListAsync(connection, "SELECT name FROM pragma_table_info('card_deck_totals');");
        Assert.DoesNotContain("id", totalColumns);
        Assert.All(
            await QueryInt64ListAsync(connection, "SELECT pk FROM pragma_table_info('card_category_observations');"),
            primaryKey => Assert.Equal(0L, primaryKey));
        Assert.All(
            await QueryInt64ListAsync(connection, "SELECT pk FROM pragma_table_info('card_deck_totals');"),
            primaryKey => Assert.Equal(0L, primaryKey));

        await ExecuteNonQueryAsync(
            connection,
            "INSERT INTO cards (normalized_card_name, display_name) VALUES ('sol ring', 'Sol Ring');");
        await ExecuteNonQueryAsync(
            connection,
            "INSERT INTO sources (source, deck_queue_id) VALUES ('archidekt_live:deck-1', NULL);");
        await ExecuteNonQueryAsync(
            connection,
            """
            INSERT INTO card_category_observations (source_id, card_id, card_name, category, board, deck_count, count, last_seen_utc)
            VALUES (1, 1, 'Sol Ring', 'Ramp', 'mainboard', 1, 1, '2026-01-01T00:00:00.0000000Z');
            """);
        await ExecuteNonQueryAsync(
            connection,
            """
            INSERT INTO card_category_observations (source_id, card_id, card_name, category, board, deck_count, count, last_seen_utc)
            VALUES (1, 1, 'Sol Ring', 'Ramp', 'sideboard', 1, 1, '2026-01-01T00:00:00.0000000Z');
            """);

        await Assert.ThrowsAsync<SqliteException>(() => ExecuteNonQueryAsync(
            connection,
            """
            INSERT INTO card_category_observations (source_id, card_id, card_name, category, board, deck_count, count, last_seen_utc)
            VALUES (1, 1, 'Sol Ring', 'Ramp', 'mainboard', 1, 1, '2026-01-01T00:00:00.0000000Z');
            """));
        await ExecuteNonQueryAsync(
            connection,
            "INSERT INTO card_deck_totals (source_id, card_id, board, deck_count, last_seen_utc) VALUES (1, 1, 'mainboard', 1, '2026-01-01T00:00:00.0000000Z');");
        await Assert.ThrowsAsync<SqliteException>(() => ExecuteNonQueryAsync(
            connection,
            "INSERT INTO card_deck_totals (source_id, card_id, board, deck_count, last_seen_utc) VALUES (1, 1, 'mainboard', 1, '2026-01-01T00:00:00.0000000Z');"));
        await Assert.ThrowsAsync<SqliteException>(() => ExecuteNonQueryAsync(
            connection,
            "INSERT INTO cards (normalized_card_name, display_name) VALUES ('sol ring', 'SOL RING');"));

        var summaryTableCount = await QuerySingleInt64Async(
            connection,
            "SELECT COUNT(1) FROM sqlite_master WHERE type = 'table' AND name = 'card_category_summary';");
        Assert.Equal(1L, summaryTableCount);
        var qualifiedTableCount = await QuerySingleInt64Async(
            connection,
            "SELECT COUNT(1) FROM sqlite_master WHERE type = 'table' AND name = 'card_category_qualified';");
        Assert.Equal(1L, qualifiedTableCount);
    }

    [Fact]
    public async Task EnsureSchema_OnLegacySqliteWithSurrogateId_LeavesTablesUnchanged()
    {
        await using (var connection = await OpenConnectionAsync())
        {
            await ExecuteNonQueryAsync(
                connection,
                "CREATE TABLE card_category_observations (id INTEGER PRIMARY KEY AUTOINCREMENT, source_id INTEGER NOT NULL, card_id INTEGER NOT NULL, card_name TEXT NOT NULL, category TEXT NOT NULL, board TEXT NOT NULL DEFAULT 'mainboard', deck_count INTEGER NOT NULL DEFAULT 0, count INTEGER NOT NULL, last_seen_utc TEXT NOT NULL);");
            await ExecuteNonQueryAsync(
                connection,
                "CREATE TABLE card_deck_totals (id INTEGER PRIMARY KEY AUTOINCREMENT, source_id INTEGER NOT NULL, card_id INTEGER NOT NULL, board TEXT NOT NULL DEFAULT 'mainboard', deck_count INTEGER NOT NULL DEFAULT 0, last_seen_utc TEXT NOT NULL);");
        }

        var repository = CreateRepository();
        await repository.EnsureSchemaAsync();
        await repository.PersistObservedCategoriesAsync("legacy:deck-1", "Sol Ring", new[] { "Ramp" }, quantity: 1, board: "mainboard", deckCountIncrement: 1);

        await using var verificationConnection = await OpenConnectionAsync();
        var observationColumns = await QueryStringListAsync(verificationConnection, "SELECT name FROM pragma_table_info('card_category_observations');");
        var totalColumns = await QueryStringListAsync(verificationConnection, "SELECT name FROM pragma_table_info('card_deck_totals');");
        Assert.Contains("id", observationColumns);
        Assert.Contains("id", totalColumns);
        Assert.Equal(1L, await QuerySingleInt64Async(verificationConnection, "SELECT COUNT(1) FROM card_category_observations WHERE card_name = 'Sol Ring' AND category = 'Ramp';"));
    }

    [Theory]
    [InlineData("ix_deck_queue_pending")]
    [InlineData("ix_deck_queue_processed_last_checked")]
    public async Task EnsureSchema_OnFreshSqlite_CreatesQueueIndexes(string indexName)
    {
        var repository = CreateRepository();

        await repository.EnsureSchemaAsync();
        await using var connection = await OpenConnectionAsync();

        var indexCount = await QuerySingleInt64Async(
            connection,
            """
            SELECT COUNT(1)
            FROM sqlite_master
            WHERE type = 'index'
              AND name = 'ix_deck_queue_commander_lower_processed';
            """);

        Assert.Equal(1, indexCount);
        Assert.Equal(1L, await QuerySingleInt64Async(
            connection,
            $"SELECT COUNT(1) FROM sqlite_master WHERE type = 'index' AND name = '{indexName}';"));
    }

    [Fact]
    public async Task GetNextUnprocessedDeckIdsAsync_MixedQueue_ReturnsPendingInInsertedOrder()
    {
        var repository = CreateRepository();
        await repository.EnsureSchemaAsync();
        await using (var connection = await OpenConnectionAsync())
        {
            await ExecuteNonQueryAsync(
                connection,
                """
                INSERT INTO deck_queue (deck_id, inserted_utc, processed, skipped) VALUES
                    ('skipped', '2026-01-01', 0, 1),
                    ('processed', '2026-01-02', 1, 0),
                    ('later', '2026-01-04', 0, 0),
                    ('first-tie', '2026-01-03', 0, 0),
                    ('second-tie', '2026-01-03', 0, 0);
                """);
        }

        Assert.Equal(new[] { "first-tie", "second-tie", "later" }, await repository.GetNextUnprocessedDeckIdsAsync(10));
        Assert.Equal(3, await repository.GetUnprocessedCountAsync());
    }

    [Fact]
    public async Task EnsureSchema_OnSqliteWithObservationsAndEmptySummary_BackfillsSummary()
    {
        var repository = CreateRepository();
        await repository.EnsureSchemaAsync();
        await using (var connection = await OpenConnectionAsync())
        {
            await ExecuteNonQueryAsync(connection, "INSERT INTO cards (normalized_card_name, display_name) VALUES ('sol ring', 'Sol Ring');");
            await ExecuteNonQueryAsync(connection, "INSERT INTO sources (source, deck_queue_id) VALUES ('source', NULL);");
            await ExecuteNonQueryAsync(connection, "INSERT INTO card_category_observations (source_id, card_id, card_name, category, board, deck_count, count, last_seen_utc) VALUES (1, 1, 'Sol Ring', 'Ramp', 'mainboard', 1, 1, '2026-01-01T00:00:00.0000000Z');");
            await ExecuteNonQueryAsync(connection, "DELETE FROM card_category_summary;");
        }

        var migrationPath = Path.Combine(_tempDirectory, "category-knowledge-migration.db");
        File.Copy(_databasePath, migrationPath);
        await new CategoryKnowledgeRepository(migrationPath).EnsureSchemaAsync();
        await using var verificationConnection = new SqliteConnection($"Data Source={migrationPath}");
        await verificationConnection.OpenAsync();
        Assert.Equal(1L, await QuerySingleInt64Async(verificationConnection, "SELECT observation_rows FROM card_category_summary WHERE card_id = 1 AND category = 'Ramp';"));
    }

    [Fact]
    public async Task GetCategoriesAsync_SolRing_ReturnsSameCategories()
    {
        var repository = CreateRepository();

        await repository.PersistObservedCategoriesAsync(
            "archidekt_live:deck-1",
            "Sol Ring",
            new[] { "Artifact", "Ramp" },
            quantity: 1,
            board: "mainboard",
            deckCountIncrement: 1);

        var categories = await repository.GetCategoriesAsync("Sol Ring");

        Assert.Equal(new[] { "Ramp" }, categories);
    }

    [Fact]
    public async Task BoardFilter_MainboardAndOther_ReturnsOnlyRequestedBoard()
    {
        var repository = CreateRepository();

        await repository.PersistObservedCategoriesAsync("archidekt_live:deck-1", "Sol Ring", new[] { "Ramp" }, quantity: 1, board: "mainboard", deckCountIncrement: 1);
        await repository.PersistObservedCategoriesAsync("archidekt_live:deck-1", "Sol Ring", new[] { "Ramp" }, quantity: 3, board: "sideboard", deckCountIncrement: 1);
        await repository.PersistCardDeckTotalsAsync("archidekt_live:deck-1", "Sol Ring", board: "mainboard", deckCountIncrement: 1);
        await repository.PersistCardDeckTotalsAsync("archidekt_live:deck-1", "Sol Ring", board: "sideboard", deckCountIncrement: 1);

        var rows = await repository.GetCategoryRowsForCardAsync("Sol Ring", boardFilter: "mainboard");
        var totals = await repository.GetCardDeckTotalsAsync("Sol Ring", boardFilter: "mainboard");

        var row = Assert.Single(rows);
        Assert.Equal("Ramp", row.Category);
        Assert.Equal("Sol Ring", row.CardName);
        Assert.Equal(1, row.Count);
        Assert.Equal(1, row.DeckCount);
        Assert.Equal(1, totals.TotalDeckCount);
        Assert.Single(totals.BoardDeckCounts);
        Assert.Equal(1, totals.BoardDeckCounts["mainboard"]);
    }

    [Fact]
    public async Task GetCategoryRowsForCardAsync_PreservesDisplayGrainRowShape()
    {
        var repository = CreateRepository();
        var rows = new[]
        {
            new CategoryKnowledgeRow("Ramp", "Sol Ring", 5, 2),
            new CategoryKnowledgeRow("Draw", "Sol Ring", 2, 1),
        };

        await repository.ReplaceSourceRowsAsync("archidekt_live:deck-1", rows, board: "mainboard", deckCount: 1);

        var results = await repository.GetCategoryRowsForCardAsync("Sol Ring", boardFilter: "mainboard");

        Assert.Equal(2, results.Count);
        Assert.Contains(results, row => row.Category == "Ramp" && row.CardName == "Sol Ring" && row.Count == 5 && row.DeckCount == 2);
        Assert.Contains(results, row => row.Category == "Draw" && row.CardName == "Sol Ring" && row.Count == 2 && row.DeckCount == 1);
    }

    [Fact]
    public async Task ReplaceSourceRowsAsync_BlankCardName_SkipsBlankRow()
    {
        var repository = CreateRepository();
        var rows = new[]
        {
            new CategoryKnowledgeRow("Ramp", " ", 1, 1),
            new CategoryKnowledgeRow("Ramp", "Sol Ring", 1, 1),
        };

        await repository.ReplaceSourceRowsAsync("blank-card-source", rows);

        Assert.Single(await repository.GetCategoryRowsForCardAsync("Sol Ring"));
        await using var connection = await OpenConnectionAsync();
        Assert.Equal(1L, Convert.ToInt64(await new SqliteCommand("SELECT COUNT(*) FROM card_category_observations;", connection).ExecuteScalarAsync()));
    }

    [Fact]
    public async Task GetCategoryRowsForCommanderAsync_IntegerJoin_ReturnsAggregate()
    {
        var repository = CreateRepository();

        await repository.AddDeckIdsAsync(new[] { "deck-1" });
        await repository.MarkDeckProcessedAsync("deck-1", "Krenko, Mob Boss");
        await repository.PersistObservedCategoriesAsync(
            "archidekt_live:deck-1",
            "Sol Ring",
            new[] { "Artifact" },
            quantity: 1,
            board: "mainboard",
            deckCountIncrement: 1);

        var rows = await repository.GetCategoryRowsForCommanderAsync("Krenko, Mob Boss");

        var row = Assert.Single(rows);
        Assert.Equal("Artifact", row.Category);
        Assert.Equal("Sol Ring", row.CardName);
        Assert.Equal(1, row.Count);
        Assert.Equal(1, row.DeckCount);
    }

    [Fact]
    public async Task LiveSource_WriteLinksSourceToExistingDeckQueueRow()
    {
        var repository = CreateRepository();

        await repository.AddDeckIdsAsync(new[] { "delta-2" });
        await repository.PersistObservedCategoriesAsync(
            "archidekt_live:delta-2",
            "Sol Ring",
            new[] { "Artifact" },
            quantity: 1,
            board: "mainboard",
            deckCountIncrement: 1);

        await using (var connection = await OpenConnectionAsync())
        {
            var linkedRows = await QuerySingleInt64Async(
                connection,
                """
                SELECT COUNT(1)
                FROM sources s
                JOIN deck_queue q ON q.id = s.deck_queue_id
                WHERE s.source = 'archidekt_live:delta-2'
                  AND q.deck_id = 'delta-2';
                """);
            Assert.Equal(1, linkedRows);
        }

        await repository.MarkDeckProcessedAsync("delta-2", "Krenko, Mob Boss");

        var rows = await repository.GetCategoryRowsForCommanderAsync("Krenko, Mob Boss");

        var row = Assert.Single(rows);
        Assert.Equal("Artifact", row.Category);
        Assert.Equal("Sol Ring", row.CardName);
        Assert.Equal(1, row.Count);
        Assert.Equal(1, row.DeckCount);
    }

    [Fact]
    public async Task DisplaySpellingVariants_AreNotCollapsed()
    {
        var repository = CreateRepository();

        await repository.PersistObservedCategoriesAsync("archidekt_live:deck-1", "Sol Ring", new[] { "Ramp" }, quantity: 1, board: "mainboard", deckCountIncrement: 1);
        await repository.PersistObservedCategoriesAsync("archidekt_live:deck-2", "SOL RING", new[] { "Ramp" }, quantity: 1, board: "mainboard", deckCountIncrement: 1);

        var rows = await repository.GetCategoryRowsForCardAsync("Sol Ring", boardFilter: "mainboard");

        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, row => row.Category == "Ramp" && row.CardName == "Sol Ring" && row.Count == 1 && row.DeckCount == 1);
        Assert.Contains(rows, row => row.Category == "Ramp" && row.CardName == "SOL RING" && row.Count == 1 && row.DeckCount == 1);
    }

    [Fact]
    public async Task ThreeSourceKinds_AggregateAndIsolateCorrectly()
    {
        var repository = CreateRepository();
        var urlSource = "archidekt_url:https://archidekt.com/decks/url-deck/test";

        await repository.AddDeckIdsAsync(new[] { "live-1", "queued-only" });
        await repository.MarkDeckProcessedAsync("live-1", "Kinnan, Bonder Prodigy");
        await repository.PersistObservedCategoriesAsync("archidekt_live:live-1", "Sol Ring", new[] { "Ramp" }, quantity: 1, board: "mainboard", deckCountIncrement: 1);
        await repository.PersistObservedCategoriesAsync("edhrec", "Sol Ring", new[] { "Ramp" }, quantity: 1, board: "mainboard");
        await repository.PersistObservedCategoriesAsync(urlSource, "Sol Ring", new[] { "Ramp" }, quantity: 2, board: "mainboard", deckCountIncrement: 1);

        var categories = await repository.GetCategoriesAsync("Sol Ring");
        var cardRows = await repository.GetCategoryRowsForCardAsync("Sol Ring", boardFilter: "mainboard");
        var commanderRows = await repository.GetCategoryRowsForCommanderAsync("Kinnan, Bonder Prodigy");
        var nextDeckIds = await repository.GetNextUnprocessedDeckIdsAsync(10);

        Assert.Equal(new[] { "Ramp" }, categories);
        var cardRow = Assert.Single(cardRows);
        Assert.Equal("Ramp", cardRow.Category);
        Assert.Equal("Sol Ring", cardRow.CardName);
        Assert.Equal(4, cardRow.Count);
        Assert.Equal(2, cardRow.DeckCount);
        var commanderRow = Assert.Single(commanderRows);
        Assert.Equal("Ramp", commanderRow.Category);
        Assert.Equal("Sol Ring", commanderRow.CardName);
        Assert.Equal(1, commanderRow.Count);
        Assert.Equal(1, commanderRow.DeckCount);
        Assert.Equal(new[] { "queued-only" }, nextDeckIds);
        Assert.DoesNotContain("edhrec", nextDeckIds);
        Assert.DoesNotContain(urlSource, nextDeckIds);
    }

    [Fact]
    public async Task GetCategoryDeckMembershipForCommanderAsync_ReturnsDistinctUnionAndMatchesFallbackFiltering()
    {
        var repository = CreateRepository();

        await repository.AddDeckIdsAsync(new[] { "deck-1", "deck-2", "deck-3" });
        await repository.MarkDeckProcessedAsync("deck-1", "Kinnan, Bonder Prodigy");
        await repository.MarkDeckProcessedAsync("deck-2", "Kinnan, Bonder Prodigy");
        await repository.MarkDeckProcessedAsync("deck-3", "Kinnan, Bonder Prodigy");

        await repository.PersistObservedCategoriesAsync("archidekt_live:deck-1", "Sol Ring", new[] { "Ramp", "Artifact" }, quantity: 1, board: "mainboard", deckCountIncrement: 1);
        await repository.PersistObservedCategoriesAsync("archidekt_live:deck-2", "Sol Ring", new[] { "Ramp", "Artifact" }, quantity: 1, board: "mainboard", deckCountIncrement: 1);
        await repository.PersistObservedCategoriesAsync("archidekt_live:deck-3", "Sol Ring", new[] { "Ramp", "Artifact" }, quantity: 1, board: "mainboard", deckCountIncrement: 1);
        await repository.PersistObservedCategoriesAsync("archidekt_live:deck-1", "Arcane Signet", new[] { "ramp", "Artifact" }, quantity: 1, board: "mainboard", deckCountIncrement: 1);
        await repository.PersistObservedCategoriesAsync("archidekt_live:deck-2", "Arcane Signet", new[] { "ramp", "Artifact" }, quantity: 1, board: "mainboard", deckCountIncrement: 1);

        var rows = await repository.GetCategoryRowsForCommanderAsync("Kinnan, Bonder Prodigy");
        var memberships = await repository.GetCategoryDeckMembershipForCommanderAsync("Kinnan, Bonder Prodigy");

        Assert.DoesNotContain(rows, row => row.CardName == "Sol Ring" && row.Category == "Artifact");
        Assert.DoesNotContain(rows, row => row.CardName == "Arcane Signet" && row.Category == "Artifact");
        Assert.DoesNotContain(memberships, membership => membership.CardName == "Sol Ring" && membership.Category == "Artifact");
        Assert.DoesNotContain(memberships, membership => membership.CardName == "Arcane Signet" && membership.Category == "Artifact");

        var rampRowDeckTotal = rows
            .Where(row => string.Equals(row.Category, "Ramp", StringComparison.OrdinalIgnoreCase))
            .Sum(row => row.DeckCount);
        var rampDistinctDecks = memberships
            .Where(membership => string.Equals(membership.Category, "Ramp", StringComparison.OrdinalIgnoreCase))
            .Select(membership => membership.DeckId)
            .Distinct()
            .Count();

        Assert.Equal(5, rampRowDeckTotal);
        Assert.Equal(3, rampDistinctDecks);
        Assert.True(rampDistinctDecks < rampRowDeckTotal);
    }

    [Fact]
    public async Task GetCategoryDeckMembershipForCommanderAsync_BoardFilterPreservesDefaultBehavior()
    {
        var repository = CreateRepository();

        await repository.AddDeckIdsAsync(new[] { "deck-1", "deck-2" });
        await repository.MarkDeckProcessedAsync("deck-1", "Kinnan, Bonder Prodigy");
        await repository.MarkDeckProcessedAsync("deck-2", "Kinnan, Bonder Prodigy");
        await repository.PersistObservedCategoriesAsync("archidekt_live:deck-1", "Sol Ring", new[] { "Ramp" }, quantity: 1, board: "mainboard", deckCountIncrement: 1);
        await repository.PersistObservedCategoriesAsync("archidekt_live:deck-2", "Swan Song", new[] { "Interaction" }, quantity: 1, board: "sideboard", deckCountIncrement: 1);

        var mainboardMemberships = await repository.GetCategoryDeckMembershipForCommanderAsync(
            "Kinnan, Bonder Prodigy",
            boardFilter: "mainboard",
            cancellationToken: CancellationToken.None);
        var defaultMemberships = await repository.GetCategoryDeckMembershipForCommanderAsync("Kinnan, Bonder Prodigy");

        var mainboardMembership = Assert.Single(mainboardMemberships);
        Assert.Equal("Sol Ring", mainboardMembership.CardName);
        Assert.DoesNotContain(mainboardMemberships, membership => membership.CardName == "Swan Song");
        Assert.Equal(2, defaultMemberships.Count);
        Assert.Contains(defaultMemberships, membership => membership.CardName == "Sol Ring");
        Assert.Contains(defaultMemberships, membership => membership.CardName == "Swan Song");
    }

    [Fact]
    public async Task GetCategoryDeckMembershipForCommanderAsync_BoardFilterMainboard_ExcludesSideboardAndMaybeboardRows()
    {
        var repository = CreateRepository();
        var deckIds = Enumerable.Range(1, 220)
            .Select(index => $"deck-{index}")
            .ToArray();

        await repository.AddDeckIdsAsync(deckIds);
        foreach (var deckId in deckIds)
        {
            await repository.MarkDeckProcessedAsync(deckId, "Kinnan, Bonder Prodigy");
        }

        for (var index = 1; index <= 100; index++)
        {
            await repository.PersistObservedCategoriesAsync(
                $"archidekt_live:deck-{index}",
                $"Mainboard Card {index}",
                new[] { "RampPlan" },
                quantity: 1,
                board: "mainboard",
                deckCountIncrement: 1);
        }

        for (var index = 101; index <= 160; index++)
        {
            await repository.PersistObservedCategoriesAsync(
                $"archidekt_live:deck-{index}",
                $"Sideboard Card {index}",
                new[] { "InteractionPlan" },
                quantity: 1,
                board: "sideboard",
                deckCountIncrement: 1);
        }

        for (var index = 161; index <= 220; index++)
        {
            await repository.PersistObservedCategoriesAsync(
                $"archidekt_live:deck-{index}",
                $"Maybeboard Card {index}",
                new[] { "ValueEngine" },
                quantity: 1,
                board: "maybeboard",
                deckCountIncrement: 1);
        }

        var allMemberships = await repository.GetCategoryDeckMembershipForCommanderAsync("Kinnan, Bonder Prodigy");
        var mainboardMemberships = await repository.GetCategoryDeckMembershipForCommanderAsync(
            "Kinnan, Bonder Prodigy",
            boardFilter: "mainboard",
            cancellationToken: CancellationToken.None);

        Assert.Equal(220, allMemberships.Count);
        Assert.Contains(allMemberships, membership => membership.CardName == "Sideboard Card 101");
        Assert.Contains(allMemberships, membership => membership.CardName == "Maybeboard Card 161");
        Assert.Equal(100, mainboardMemberships.Count);
        Assert.DoesNotContain(mainboardMemberships, membership => membership.CardName == "Sideboard Card 101");
        Assert.DoesNotContain(mainboardMemberships, membership => membership.CardName == "Maybeboard Card 161");
    }

    [Fact]
    public async Task GetCategoryDeckMembershipForCommanderAsync_BoardFilterMainboard_ExcludesNonMainboardRowsForSingleOversizedDeck()
    {
        var repository = CreateRepository();

        await repository.AddDeckIdsAsync(new[] { "deck-oversized" });
        await repository.MarkDeckProcessedAsync("deck-oversized", "Kinnan, Bonder Prodigy");

        for (var index = 1; index <= 100; index++)
        {
            await repository.PersistObservedCategoriesAsync(
                "archidekt_live:deck-oversized",
                $"Oversized Mainboard Card {index}",
                new[] { "RampPlan" },
                quantity: 1,
                board: "mainboard",
                deckCountIncrement: 1);
        }

        for (var index = 101; index <= 160; index++)
        {
            await repository.PersistObservedCategoriesAsync(
                "archidekt_live:deck-oversized",
                $"Oversized Sideboard Card {index}",
                new[] { "InteractionPlan" },
                quantity: 1,
                board: "sideboard",
                deckCountIncrement: 1);
        }

        for (var index = 161; index <= 220; index++)
        {
            await repository.PersistObservedCategoriesAsync(
                "archidekt_live:deck-oversized",
                $"Oversized Maybeboard Card {index}",
                new[] { "ValueEngine" },
                quantity: 1,
                board: "maybeboard",
                deckCountIncrement: 1);
        }

        var allMemberships = await repository.GetCategoryDeckMembershipForCommanderAsync("Kinnan, Bonder Prodigy");
        var mainboardMemberships = await repository.GetCategoryDeckMembershipForCommanderAsync(
            "Kinnan, Bonder Prodigy",
            boardFilter: "mainboard",
            cancellationToken: CancellationToken.None);

        Assert.Equal(220, allMemberships.Count);
        Assert.Contains(allMemberships, membership => membership.CardName == "Oversized Sideboard Card 101");
        Assert.Contains(allMemberships, membership => membership.CardName == "Oversized Maybeboard Card 161");
        Assert.Equal(100, mainboardMemberships.Count);
        Assert.DoesNotContain(mainboardMemberships, membership => membership.CardName == "Oversized Sideboard Card 101");
        Assert.DoesNotContain(mainboardMemberships, membership => membership.CardName == "Oversized Maybeboard Card 161");
    }

    [Fact]
    public async Task GetDeckCardsForCommanderAsync_CardTaggedSpecificInOneDeckAndGenericInAnother_ReturnsCardForBothDecks()
    {
        var repository = CreateRepository();

        await repository.AddDeckIdsAsync(new[] { "deck-1", "deck-2" });
        await repository.MarkDeckProcessedAsync("deck-1", "Kinnan, Bonder Prodigy");
        await repository.MarkDeckProcessedAsync("deck-2", "Kinnan, Bonder Prodigy");
        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:deck-1", [DeckCard("Sol Ring", ["Ramp"])]);
        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:deck-2", [DeckCard("Sol Ring", ["Artifact"])]);

        var deckCards = await repository.GetDeckCardsForCommanderAsync("Kinnan, Bonder Prodigy");

        Assert.Equal(2, deckCards.Count);
        Assert.All(deckCards, deckCard => Assert.Equal("Sol Ring", deckCard.CardName));
        Assert.NotEqual(deckCards[0].DeckId, deckCards[1].DeckId);
    }

    [Fact]
    public async Task GetDeckCardsForCommanderAsync_CardWithOnlyJunkLabel_ReturnsCard()
    {
        var repository = CreateRepository();

        await repository.AddDeckIdsAsync(new[] { "deck-1" });
        await repository.MarkDeckProcessedAsync("deck-1", "Kinnan, Bonder Prodigy");
        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:deck-1", [DeckCard("Sol Ring", ["2 drops"])]);

        var deckCards = await repository.GetDeckCardsForCommanderAsync("Kinnan, Bonder Prodigy");

        var deckCard = Assert.Single(deckCards);
        Assert.Equal("Sol Ring", deckCard.CardName);
    }

    [Fact]
    public async Task GetDeckCardsForCommanderAsync_Boards_ReturnsOnlySelectedBoards()
    {
        var repository = CreateRepository();

        await repository.AddDeckIdsAsync(new[] { "deck-1" });
        await repository.MarkDeckProcessedAsync("deck-1", "Kinnan, Bonder Prodigy");
        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:deck-1",
        [
            DeckCard("Sol Ring", ["Ramp"]),
            DeckCard("Kinnan, Bonder Prodigy", ["Ramp"], "commander"),
            DeckCard("Arcane Signet", ["Ramp"], "sideboard"),
            DeckCard("Mind Stone", ["Ramp"], "maybeboard")
        ]);

        var deckCards = await repository.GetDeckCardsForCommanderAsync("Kinnan, Bonder Prodigy", boards: ["mainboard"]);

        var deckCard = Assert.Single(deckCards);
        Assert.Equal("Sol Ring", deckCard.CardName);
        Assert.Equal("mainboard", deckCard.Board);

        var selected = await repository.GetDeckCardsForCommanderAsync(
            "Kinnan, Bonder Prodigy", boards: [" MAINBOARD ", "SIDEBOARD"]);
        Assert.Equal(
            new[] { ("Sol Ring", "mainboard"), ("Arcane Signet", "sideboard") },
            selected.OrderBy(card => card.Board).Select(card => (card.CardName, card.Board)));

        var researchBoards = await repository.GetDeckCardsForCommanderAsync(
            "Kinnan, Bonder Prodigy", boards: ["mainboard", "commander"]);
        Assert.Equal(
            new[] { ("Kinnan, Bonder Prodigy", "commander"), ("Sol Ring", "mainboard") },
            researchBoards.OrderBy(card => card.Board).Select(card => (card.CardName, card.Board)));

        var all = await repository.GetDeckCardsForCommanderAsync("Kinnan, Bonder Prodigy");
        Assert.Equal(new[] { "commander", "mainboard", "maybeboard", "sideboard" }, all.Select(card => card.Board).Order());
    }

    [Fact]
    public async Task GetDeckCardsForCommanderAsync_CardWithSeveralCategories_ReturnsOneRowPerDeck()
    {
        var repository = CreateRepository();

        await repository.AddDeckIdsAsync(new[] { "deck-1" });
        await repository.MarkDeckProcessedAsync("deck-1", "Kinnan, Bonder Prodigy");
        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:deck-1", [DeckCard("Sol Ring", ["Ramp", "Mana Rock"])]);

        var deckCards = await repository.GetDeckCardsForCommanderAsync("Kinnan, Bonder Prodigy");

        var deckCard = Assert.Single(deckCards);
        Assert.Equal("Sol Ring", deckCard.CardName);
    }

    [Fact]
    public async Task GetDeckCardsForCommanderAsync_SkippedDeck_IsExcluded()
    {
        var repository = CreateRepository();

        await repository.AddDeckIdsAsync(new[] { "deck-1", "deck-2" });
        await repository.MarkDeckProcessedAsync("deck-1", "Kinnan, Bonder Prodigy");
        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:deck-1", [DeckCard("Sol Ring", ["Ramp"])]);
        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:deck-2", [DeckCard("Arcane Signet", ["Ramp"])]);
        await repository.MarkDeckProcessedAsync("deck-2", "Kinnan, Bonder Prodigy", skip: true);

        var deckCards = await repository.GetDeckCardsForCommanderAsync("Kinnan, Bonder Prodigy");

        var deckCard = Assert.Single(deckCards);
        Assert.Equal("Sol Ring", deckCard.CardName);
    }

    [Fact]
    public async Task GetDeckCardsForCommanderAsync_CardWithoutCategory_ReturnsCard()
    {
        var repository = CreateRepository();

        await repository.AddDeckIdsAsync(["deck-1"]);
        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:deck-1",
        [
            DeckCard("Sol Ring", ["Ramp"]),
            DeckCard("Mana Crypt")
        ]);
        await repository.MarkDeckProcessedAsync("deck-1", "Kinnan, Bonder Prodigy");

        var deckCards = await repository.GetDeckCardsForCommanderAsync("Kinnan, Bonder Prodigy");

        Assert.Equal(new[] { "Mana Crypt", "Sol Ring" }, deckCards.Select(deckCard => deckCard.CardName).OrderBy(name => name, StringComparer.Ordinal));
    }

    [Fact]
    public async Task GetDeckCardsForCommanderAsync_DeckWithoutAnyCategory_ReturnsItsCards()
    {
        var repository = CreateRepository();

        await repository.AddDeckIdsAsync(["deck-1"]);
        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:deck-1", [DeckCard("Mana Crypt")]);
        await repository.MarkDeckProcessedAsync("deck-1", "Kinnan, Bonder Prodigy");

        var deckCards = await repository.GetDeckCardsForCommanderAsync("Kinnan, Bonder Prodigy");

        var deckCard = Assert.Single(deckCards);
        Assert.Equal("Mana Crypt", deckCard.CardName);
    }

    [Fact]
    public async Task GetDeckCardsForCommanderAsync_UnprocessedDeck_IsExcluded()
    {
        var repository = CreateRepository();

        await repository.AddDeckIdsAsync(["deck-1"]);
        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:deck-1", [DeckCard("Sol Ring", ["Ramp"])]);
        await using var connection = await OpenConnectionAsync();
        await ExecuteNonQueryAsync(connection, "UPDATE deck_queue SET commander_name = 'Kinnan, Bonder Prodigy' WHERE deck_id = 'deck-1';");

        var deckCards = await repository.GetDeckCardsForCommanderAsync("Kinnan, Bonder Prodigy");

        Assert.Empty(deckCards);
    }

    [Fact]
    public async Task GetDeckCardsForCommanderAsync_CommanderNameDifferentCase_ReturnsCards()
    {
        var repository = CreateRepository();

        await repository.AddDeckIdsAsync(["deck-1"]);
        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:deck-1", [DeckCard("Sol Ring", ["Ramp"])]);
        await repository.MarkDeckProcessedAsync("deck-1", "Kinnan, Bonder Prodigy");

        var deckCards = await repository.GetDeckCardsForCommanderAsync("kinnan, bonder prodigy");

        var deckCard = Assert.Single(deckCards);
        Assert.Equal("Sol Ring", deckCard.CardName);
    }

    [Fact]
    public async Task GetContentHashesByIdsAsync_ReturnsHashedNullAndMissingEntriesAsExpected()
    {
        var repository = CreateRepository();

        await repository.AddDeckIdsAsync(new[] { "deck-1", "deck-2" });
        await repository.MarkDeckProcessedAsync("deck-1", "Kinnan, Bonder Prodigy");
        await repository.MarkDeckProcessedAsync("deck-2", "Kinnan, Bonder Prodigy");
        await repository.SetContentHashAsync("deck-1", "hash-1");

        await using var connection = await OpenConnectionAsync();
        var deckQueueIds = await QueryInt64ListAsync(
            connection,
            "SELECT id FROM deck_queue WHERE deck_id IN ('deck-1', 'deck-2') ORDER BY deck_id;");

        var hashes = await repository.GetContentHashesByIdsAsync(new[] { deckQueueIds[0], deckQueueIds[1], 999999L });

        Assert.Equal("hash-1", hashes[deckQueueIds[0]]);
        Assert.True(hashes.ContainsKey(deckQueueIds[1]));
        Assert.Null(hashes[deckQueueIds[1]]);
        Assert.False(hashes.ContainsKey(999999L));
    }

    [Fact]
    public async Task UrlImportSource_ContributesToCardRowsWithoutQueueing()
    {
        var repository = CreateRepository();
        var source = "archidekt_url:https://archidekt.com/decks/777777/test";

        await repository.PersistObservedCategoriesAsync(source, "Sol Ring", new[] { "Ramp" }, quantity: 2, board: "mainboard", deckCountIncrement: 1);

        var rows = await repository.GetCategoryRowsForCardAsync("Sol Ring", boardFilter: "mainboard");
        var nextDeckIds = await repository.GetNextUnprocessedDeckIdsAsync(10);

        var row = Assert.Single(rows);
        Assert.Equal("Ramp", row.Category);
        Assert.Equal("Sol Ring", row.CardName);
        Assert.Equal(2, row.Count);
        Assert.Equal(1, row.DeckCount);
        Assert.Empty(nextDeckIds);
    }

    [Fact]
    public async Task SameCardAcrossTwoDecks_InternsToOneCardRow()
    {
        var repository = CreateRepository();

        await repository.AddDeckIdsAsync(new[] { "deck-1", "deck-2" });
        await repository.PersistObservedCategoriesAsync("archidekt_live:deck-1", "Sol Ring", new[] { "Ramp" }, quantity: 1, board: "mainboard", deckCountIncrement: 1);
        await repository.PersistObservedCategoriesAsync("archidekt_live:deck-2", "Sol Ring", new[] { "Ramp" }, quantity: 2, board: "mainboard", deckCountIncrement: 1);
        await repository.PersistCardDeckTotalsAsync("archidekt_live:deck-1", "Sol Ring", board: "mainboard", deckCountIncrement: 1);
        await repository.PersistCardDeckTotalsAsync("archidekt_live:deck-2", "Sol Ring", board: "mainboard", deckCountIncrement: 1);

        var rows = await repository.GetCategoryRowsForCardAsync("Sol Ring", boardFilter: "mainboard");
        var totals = await repository.GetCardDeckTotalsAsync("Sol Ring", boardFilter: "mainboard");
        await using var connection = await OpenConnectionAsync();
        var cardRows = await QuerySingleInt64Async(connection, "SELECT COUNT(1) FROM cards WHERE normalized_card_name = 'sol ring';");
        var sourceRows = await QuerySingleInt64Async(connection, "SELECT COUNT(1) FROM sources WHERE source IN ('archidekt_live:deck-1', 'archidekt_live:deck-2');");

        var row = Assert.Single(rows);
        Assert.Equal("Ramp", row.Category);
        Assert.Equal("Sol Ring", row.CardName);
        Assert.Equal(3, row.Count);
        Assert.Equal(2, row.DeckCount);
        Assert.Equal(2, totals.TotalDeckCount);
        Assert.Equal(2, totals.BoardDeckCounts["mainboard"]);
        Assert.Equal(1, cardRows);
        Assert.Equal(2, sourceRows);
    }

    [Fact]
    public async Task EnsureSchema_OnLegacyDeckQueue_AddsMetadataColumnsWithoutBackfill()
    {
        await using (var connection = await OpenConnectionAsync())
        {
            await ExecuteNonQueryAsync(
                connection,
                """
                CREATE TABLE deck_queue (
                    id INTEGER PRIMARY KEY,
                    deck_id TEXT NOT NULL,
                    inserted_utc TEXT NOT NULL,
                    processed INTEGER NOT NULL DEFAULT 0,
                    skipped INTEGER NOT NULL DEFAULT 0,
                    last_checked_utc TEXT,
                    commander_name TEXT NULL,
                    content_hash TEXT NULL
                );
                INSERT INTO deck_queue (deck_id, inserted_utc) VALUES ('legacy-deck', '2026-08-01T12:00:00.0000000+00:00');
                """);
        }

        var repository = CreateRepository();
        await repository.EnsureSchemaAsync();
        await repository.EnsureSchemaAsync();

        await using var migrated = await OpenConnectionAsync();
        var columns = await QueryStringListAsync(migrated, "SELECT name FROM pragma_table_info('deck_queue');");
        Assert.Contains("archidekt_edh_bracket", columns);
        Assert.Contains("archidekt_deck_format", columns);
        Assert.Contains("archidekt_theorycrafted", columns);
        Assert.Contains("archidekt_created_utc", columns);
        Assert.Contains("archidekt_updated_utc", columns);
        Assert.Contains("archidekt_metadata_captured_utc", columns);
        Assert.Equal(1L, await QuerySingleInt64Async(migrated, "SELECT COUNT(1) FROM deck_queue WHERE deck_id = 'legacy-deck' AND archidekt_metadata_captured_utc IS NULL;"));
    }

    [Fact]
    public async Task EnsureSchema_OnLegacyCommanderSummary_AddsAndBackfillsSearchKey()
    {
        await using (var connection = await OpenConnectionAsync())
        {
            await ExecuteNonQueryAsync(connection, "CREATE TABLE processed_commander_summary (commander_name TEXT NOT NULL PRIMARY KEY, deck_count INTEGER NOT NULL, last_processed_utc TEXT NULL); INSERT INTO processed_commander_summary VALUES ('Éowyn, Lady of Rohan', 1, NULL); INSERT INTO processed_commander_summary VALUES ('Krenko, Mob Boss', 1, NULL);");
        }

        var repository = CreateRepository();
        await repository.EnsureSchemaAsync();
        await repository.EnsureSchemaAsync();
        await using var migrated = await OpenConnectionAsync();

        Assert.Equal(1, await QuerySingleInt64Async(migrated, "SELECT COUNT(1) FROM pragma_table_info('processed_commander_summary') WHERE name = 'commander_name_search_key';"));
        Assert.Equal(2, await QuerySingleInt64Async(migrated, "SELECT COUNT(1) FROM processed_commander_summary WHERE commander_name_search_key IS NOT NULL;"));
    }

    [Fact]
    public async Task EnsureSchema_OnLegacyCommanderSummary_BackfillsAccentedKey()
    {
        await using (var connection = await OpenConnectionAsync())
        {
            await ExecuteNonQueryAsync(connection, "CREATE TABLE processed_commander_summary (commander_name TEXT NOT NULL PRIMARY KEY, deck_count INTEGER NOT NULL, last_processed_utc TEXT NULL); INSERT INTO processed_commander_summary VALUES ('Éowyn, Lady of Rohan', 1, NULL);");
        }

        await CreateRepository().EnsureSchemaAsync();
        await using var migrated = await OpenConnectionAsync();
        Assert.Equal("eowyn, lady of rohan", await QuerySingleStringAsync(migrated, "SELECT commander_name_search_key FROM processed_commander_summary;"));
    }

    [Fact]
    public async Task EnsureSchema_AfterSearchKeyBackfill_DoesNotRunBackfillAgainForSameDatabase()
    {
        var repository = CreateRepository();
        await repository.EnsureSchemaAsync();
        await using (var connection = await OpenConnectionAsync())
        {
            await ExecuteNonQueryAsync(connection, "INSERT INTO processed_commander_summary (commander_name, deck_count, last_processed_utc, commander_name_search_key) VALUES ('Éomer, Marshal of Rohan', 1, NULL, NULL);");
        }

        await repository.EnsureSchemaAsync();
        await using var migrated = await OpenConnectionAsync();
        Assert.Null(await QuerySingleStringAsync(migrated, "SELECT commander_name_search_key FROM processed_commander_summary WHERE commander_name = 'Éomer, Marshal of Rohan';"));
    }

    [Fact]
    public async Task EnsureSchema_ConcurrentCallsOnLegacyDeckQueue_DoNotThrow()
    {
        for (var databaseNumber = 0; databaseNumber < 12; databaseNumber++)
        {
            var databasePath = Path.Combine(_tempDirectory, $"concurrent-{databaseNumber}.db");
            await using (var connection = new SqliteConnection($"Data Source={databasePath}"))
            {
                await connection.OpenAsync();
                await ExecuteNonQueryAsync(
                    connection,
                    """
                    CREATE TABLE deck_queue (
                        deck_id TEXT PRIMARY KEY NOT NULL,
                        commander_name TEXT NULL,
                        inserted_utc TEXT NOT NULL,
                        last_checked_utc TEXT NULL,
                        processed INTEGER NOT NULL DEFAULT 0,
                        skipped INTEGER NOT NULL DEFAULT 0
                    );
                    """);
            }

            var repository = new CategoryKnowledgeRepository(databasePath);

            await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => repository.EnsureSchemaAsync())));
        }
    }

    private static DeckEntry DeckCard(string name, IReadOnlyList<string>? categoryLabels = null, string board = "mainboard")
        => new()
        {
            Name = name,
            NormalizedName = CardNormalizer.Normalize(name),
            Quantity = 1,
            Board = board,
            CategoryLabels = categoryLabels
        };

    private CategoryKnowledgeRepository CreateRepository() => new(_databasePath);

    private async Task<SqliteConnection> OpenConnectionAsync()
    {
        var connection = new SqliteConnection($"Data Source={_databasePath}");
        await connection.OpenAsync();
        return connection;
    }

    private static async Task ExecuteNonQueryAsync(SqliteConnection connection, string commandText)
    {
        var command = connection.CreateCommand();
        command.CommandText = commandText;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<IReadOnlyList<long>> QueryInt64ListAsync(SqliteConnection connection, string commandText)
    {
        var command = connection.CreateCommand();
        command.CommandText = commandText;

        var values = new List<long>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            values.Add(reader.GetInt64(0));
        }

        return values;
    }

    private static async Task<IReadOnlyList<string>> QueryStringListAsync(SqliteConnection connection, string commandText)
    {
        var command = connection.CreateCommand();
        command.CommandText = commandText;

        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    private static async Task<long> QuerySingleInt64Async(SqliteConnection connection, string commandText)
    {
        var command = connection.CreateCommand();
        command.CommandText = commandText;
        var result = await command.ExecuteScalarAsync();
        return Convert.ToInt64(result);
    }

    private static async Task<string?> QuerySingleStringAsync(SqliteConnection connection, string commandText)
    {
        var command = connection.CreateCommand();
        command.CommandText = commandText;
        return await command.ExecuteScalarAsync() as string;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDirectory))
            {
                Directory.Delete(_tempDirectory, recursive: true);
            }
        }
        catch
        {
        }
    }
}
