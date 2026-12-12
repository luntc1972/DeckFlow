using System.Data.Common;
using Dapper;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Models;
using DeckFlow.Core.Storage;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace DeckFlow.Core.Tests.Knowledge;

public sealed class BoardCategoryRoleLookupTests
{
    [Fact]
    public Task Sqlite_BoardRolesUseDistinctDecksAndThresholds()
        => WithSqliteAsync(ReadAndVerifyLookupFixtureAsync);

    [CreatorSuppressionPostgresFact]
    public async Task Postgres_BoardRolesMatchSqliteOnSameFixture()
    {
        var sqlite = await WithSqliteAsync(ReadAndVerifyLookupFixtureAsync);
        var connectionString = Environment.GetEnvironmentVariable("DECKFLOW_TEST_POSTGRES")!;
        var schema = $"board_role_lookup_{Guid.NewGuid():N}";
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await admin.ExecuteAsync($"CREATE SCHEMA {schema};");
        try
        {
            var builder = new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = schema, Pooling = false };
            var info = new RelationalDatabaseConnection(RelationalDatabaseProvider.Postgres, builder.ConnectionString);
            var postgres = await ReadAndVerifyLookupFixtureAsync(info);
            Assert.Equal(sqlite, postgres);
        }
        finally
        {
            await admin.ExecuteAsync($"DROP SCHEMA {schema} CASCADE;");
        }
    }

    [Fact]
    public Task Sqlite_BoardRolesSurviveArchiveAndRestore()
        => WithSqliteAsync(async info =>
        {
            await using var connection = info.CreateConnection();
            await connection.OpenAsync();
            await VerifyArchiveRoundTripAsync(connection, info);
            return true;
        });

    [Fact]
    public void Fold_OneArchivedSourceCountsAliasedRoleOnce()
    {
        var contribution = Assert.Single(CategoryDeckCountAggregation.Fold(
        [
            new(7, 11, "mainboard", "Draw", 1),
            new(7, 11, "mainboard", "Card Draw", 1)
        ]));

        Assert.Equal((11L, "draw", "mainboard", 1, 1, 2), contribution);
    }

    internal static async Task VerifyArchiveRoundTripAsync(DbConnection connection, RelationalDatabaseConnection info)
    {
        var repository = new CategoryKnowledgeRepository(info);
        await repository.EnsureSchemaAsync();
        var options = CategoryLookupOptions.CutLabMeaningful with { MinimumDistinctDecks = 1 };
        DeckEntry[] tagged =
        [
            new() { Name = "Sol Ring", NormalizedName = "sol ring", Board = "mainboard", Quantity = 4, CategoryLabels = ["Draw", "Card Draw"] }
        ];
        DeckEntry[] untagged =
        [
            new() { Name = "Sol Ring", NormalizedName = "sol ring", Board = "mainboard", Quantity = 1 }
        ];
        await repository.AddDeckIdsAsync(["711", "712", "713"]);
        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:711", tagged);
        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:712", untagged);
        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:713", tagged);
        await repository.MarkDeckProcessedAsync("711", "Test Commander", skip: false);
        await repository.MarkDeckProcessedAsync("712", "Test Commander", skip: false);
        await repository.MarkDeckProcessedAsync("713", "Test Commander", skip: false);
        var taggedId = await connection.QuerySingleAsync<long>("SELECT id FROM deck_queue WHERE deck_id = '711';");
        var untaggedId = await connection.QuerySingleAsync<long>("SELECT id FROM deck_queue WHERE deck_id = '712';");
        var secondTaggedId = await connection.QuerySingleAsync<long>("SELECT id FROM deck_queue WHERE deck_id = '713';");

        await AssertCountsAsync();
        Assert.Equal(1, await repository.RemoveStoredDecksAsync([(taggedId, DeckSkipReasons.Retention)]));
        // Why: the two tagged decks now contribute to the very same role from opposite stores.
        await AssertCountsAsync();
        Assert.Equal(1, await repository.RemoveStoredDecksAsync([(untaggedId, DeckSkipReasons.Retention)]));
        await AssertCountsAsync();
        Assert.Equal(1, await repository.RemoveStoredDecksAsync([(secondTaggedId, DeckSkipReasons.Retention)]));
        await AssertCountsAsync();

        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:711", tagged);
        await AssertCountsAsync();
        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:712", untagged);
        await AssertCountsAsync();
        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_live:713", tagged);
        await AssertCountsAsync();

        Assert.Equal(0, await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM card_category_deck_archive;"));
        Assert.Equal(0, await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM card_deck_totals_archive;"));

        async Task AssertCountsAsync()
        {
            var lookup = await repository.GetBoardRolesForNamesAsync(["Sol Ring"], "mainboard", options);
            var role = Assert.Single(lookup["Sol Ring"]);
            Assert.Equal(new BoardCategoryRole("draw", 2, 3), role);
            Assert.Equal(2d / 3, role.Share);
        }
    }

    private static async Task<(string Lookup, string Card, BoardCategoryRole Role)[]> ReadAndVerifyLookupFixtureAsync(
        RelationalDatabaseConnection info)
    {
        var repository = new CategoryKnowledgeRepository(info);
        await repository.EnsureSchemaAsync();
        await using var connection = info.CreateConnection();
        await connection.OpenAsync();
        await connection.ExecuteAsync(PresenceFixtureSql);
        await connection.ExecuteAsync(LabelFixtureSql, new { tabAlias = "Card\tDraw", nonAsciiLabel = "Élan" });

        string[] names = ["Sol Ring", "SOL RING", "Arcane Signet", "Missing Card"];
        var main = await repository.GetBoardRolesForNamesAsync(names, " MAINBOARD ");
        var extended = await repository.GetBoardRolesForNamesAsync(names, "mainboard",
            CategoryLookupOptions.CutLabMeaningful with { MaximumRolesPerCard = 20 });
        var maybe = await repository.GetBoardRolesForNamesAsync(names, "maybeboard");

        Assert.Equal(3, main.Count);
        Assert.Equal(
            new BoardCategoryRole[] { new("alpha", 5, 20), new("beta", 5, 20), new("draw", 5, 20) },
            main["SOL RING"]);
        Assert.Equal(0.25, main["Sol Ring"][2].Share);
        Assert.Equal(new BoardCategoryRole("ramp", 30, 200), Assert.Single(main["Arcane Signet"]));
        Assert.Equal(0.15, main["Arcane Signet"][0].Share);
        Assert.Empty(main["Missing Card"]);
        Assert.Equal(new[] { "alpha", "beta", "draw", "zeta" }, extended["Sol Ring"].Select(role => role.CanonicalRole));
        Assert.Equal(new BoardCategoryRole("removal", 5, 5), Assert.Single(maybe["Sol Ring"]));
        Assert.Empty(maybe["Arcane Signet"]);
        Assert.Contains("Tutor", await repository.GetCategoriesAsync("Sol Ring"));
        Assert.Contains("Rare Role", await repository.GetCategoriesAsync("Arcane Signet"));

        return new[] { ("main", main), ("extended", extended), ("maybe", maybe) }
            .SelectMany(lookup => lookup.Item2.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .SelectMany(pair => pair.Value.Select(role => (lookup.Item1, pair.Key, role))))
            .ToArray();
    }

    private static async Task<T> WithSqliteAsync<T>(Func<RelationalDatabaseConnection, Task<T>> run)
    {
        var path = Path.Combine(Path.GetTempPath(), $"board_role_lookup_{Guid.NewGuid():N}.db");
        var builder = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false };
        var info = new RelationalDatabaseConnection(RelationalDatabaseProvider.Sqlite, builder.ConnectionString);
        try
        {
            return await run(info);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private const string PresenceFixtureSql = """
        WITH RECURSIVE numbers(n) AS (
            SELECT 1 UNION ALL SELECT n + 1 FROM numbers WHERE n < 200
        )
        INSERT INTO deck_queue (id, deck_id, inserted_utc, processed)
        SELECT n, CAST(n AS TEXT), '2026-12-12', 1 FROM numbers;
        INSERT INTO sources (id, source, deck_queue_id)
        SELECT id, 'archidekt_live:' || deck_id, id FROM deck_queue;
        INSERT INTO sources (id, source, deck_queue_id)
        VALUES (201, 'duplicate-source', 1), (202, 'url-import', NULL);
        INSERT INTO cards (id, normalized_card_name, display_name)
        VALUES (1, 'sol ring', 'Sol Ring'), (2, 'arcane signet', 'Arcane Signet');
        INSERT INTO card_deck_totals (source_id, card_id, board, deck_count, last_seen_utc)
        SELECT id, 1, 'mainboard', 1, '2026-12-12' FROM sources WHERE id <= 20 OR id > 200
        UNION ALL
        SELECT id, 2, 'mainboard', 1, '2026-12-12' FROM sources WHERE id <= 200
        UNION ALL
        SELECT id, 1, 'maybeboard', 1, '2026-12-12' FROM sources WHERE id <= 5;
        """;

    private const string LabelFixtureSql = """
        WITH labels(card_id, board, category, max_source_id) AS (
            VALUES (1, 'mainboard', 'Draw', 5), (1, 'mainboard', @tabAlias, 5),
                (1, 'mainboard', 'Alpha', 5), (1, 'mainboard', 'Beta', 5), (1, 'mainboard', 'Zeta', 5),
                (1, 'mainboard', 'Tutor', 4), (1, 'mainboard', 'Artifacts', 5),
                (1, 'mainboard', 'Mainboard', 5), (1, 'mainboard', 'Maybeboard', 5),
                (1, 'mainboard', 'Ramp!', 5), (1, 'mainboard', 'Noise7', 5),
                (1, 'mainboard', 'Too many words for label', 5), (1, 'mainboard', @nonAsciiLabel, 5),
                (1, 'maybeboard', 'Removal', 5),
                (2, 'mainboard', 'Rare Role', 5), (2, 'mainboard', 'Ramp', 30)
        )
        INSERT INTO card_category_observations
            (source_id, card_id, card_name, category, board, deck_count, count, last_seen_utc)
        SELECT s.id, c.id, c.display_name, l.category, l.board, 1, 4, '2026-12-12'
        FROM labels l
        JOIN cards c ON c.id = l.card_id
        JOIN sources s ON s.id <= l.max_source_id
        UNION ALL
        SELECT 201, 1, 'Sol Ring', 'Card Draw', 'mainboard', 3, 8, '2026-12-12'
        UNION ALL
        SELECT 202, 1, 'Sol Ring', 'Draw', 'mainboard', 1, 1, '2026-12-12';
        """;
}
