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
    /// <summary>Pins the default board-role thresholds and the options that carry them.</summary>
    [Fact]
    public void BoardRoleDefaults_AreUsedByLookupOptions()
    {
        Assert.Equal(5, BoardRoleDefaults.MinimumDistinctDecks);
        Assert.Equal(0.15, BoardRoleDefaults.MinimumRoleShare);
        Assert.Equal(3, BoardRoleDefaults.MaximumRolesPerCard);

        foreach (var options in new[] { BoardRoleDefaults.Options, new CategoryLookupOptions(0.25, 2) })
        {
            Assert.Equal(5, options.MinimumDistinctDecks);
            Assert.Equal(0.15, options.MinimumRoleShare);
            Assert.Equal(3, options.MaximumRolesPerCard);
        }

        Assert.Equal(CategoryLookupOptions.CutLabMeaningful.MinimumObservationShare, BoardRoleDefaults.Options.MinimumObservationShare);
        Assert.Equal(CategoryLookupOptions.CutLabMeaningful.MaximumCategoriesPerCard, BoardRoleDefaults.Options.MaximumCategoriesPerCard);
    }

    [Fact]
    public Task Sqlite_BoardRolesUseDistinctDecksAndThresholds()
        => WithSqliteAsync(ReadAndVerifyLookupFixtureAsync);

    [CreatorSuppressionPostgresFact]
    public async Task Postgres_BoardRolesMatchSqliteOnSameFixture()
    {
        var sqlite = await WithSqliteAsync(ReadAndVerifyLookupFixtureAsync);
        await WithPostgresAsync(async info =>
        {
            var postgres = await ReadAndVerifyLookupFixtureAsync(info);
            Assert.Equal(sqlite, postgres);
        });
    }

    [Fact]
    public Task Sqlite_BoardAwareBaselineUsesCanonicalDeckShares()
        => WithSqliteAsync(async info =>
        {
            await VerifyBoardAwareBaselineAsync(info);
            return true;
        });

    [CreatorSuppressionPostgresFact]
    public Task Postgres_BoardAwareBaselineUsesCanonicalDeckShares()
        => WithPostgresAsync(VerifyBoardAwareBaselineAsync);

    private static async Task VerifyBoardAwareBaselineAsync(RelationalDatabaseConnection info)
    {
        var repository = new CategoryKnowledgeRepository(info);
        await repository.AddDeckIdsAsync(["711", "712", "713", "714"]);
        await WriteAsync("711", false,
            Entry("Opt", "mainboard", "Draw", "Card Draw", "Creature", "Bad Label?"),
            Entry("Farseek", "commander", "Ramp"),
            Entry("Raise the Alarm", "maybeboard", "Tokens"));
        await WriteAsync("712", false, Entry("Opt", "mainboard"));
        await WriteAsync("713", false, Entry("Raise the Alarm", "maybeboard", "Tokens"));
        await WriteAsync("714", true, Entry("Opt", "mainboard", "Draw"));

        var combined = await repository.GetBoardAwareGlobalCategoryBaselineAsync(["mainboard", "commander"]);
        Assert.Equal(2, combined.TotalDecks);
        Assert.Equal(2, combined.DecksWithCategory.Count);
        Assert.Equal(1, combined.DecksWithCategory["draw"]);
        Assert.Equal(1, combined.DecksWithCategory["ramp"]);
        Assert.Equal(new KeyValuePair<string, int>("draw|ramp", 1), Assert.Single(combined.DecksWithCategoryPair));

        var main = await repository.GetBoardAwareGlobalCategoryBaselineAsync(["mainboard"]);
        Assert.Equal(2, main.TotalDecks);
        Assert.Equal(new KeyValuePair<string, int>("draw", 1), Assert.Single(main.DecksWithCategory));
        Assert.Empty(main.DecksWithCategoryPair);

        static DeckEntry Entry(string name, string board, params string[] labels) => new()
        {
            Name = name,
            NormalizedName = name.ToLowerInvariant(),
            Quantity = 1,
            Board = board,
            CategoryLabels = labels
        };

        async Task WriteAsync(string id, bool skip, params DeckEntry[] entries)
        {
            await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, $"archidekt_live:{id}", entries);
            await repository.MarkDeckProcessedAsync(id, "Test Commander", skip: skip);
        }
    }

    internal static async Task WithPostgresAsync(Func<RelationalDatabaseConnection, Task> run)
    {
        var connectionString = Environment.GetEnvironmentVariable("DECKFLOW_TEST_POSTGRES")!;
        var schema = $"board_role_lookup_{Guid.NewGuid():N}";
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await admin.ExecuteAsync($"CREATE SCHEMA {schema};");
        try
        {
            var builder = new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = schema, Pooling = false };
            var info = new RelationalDatabaseConnection(RelationalDatabaseProvider.Postgres, builder.ConnectionString);
            await run(info);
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
        var options = BoardRoleDefaults.Options with { MinimumDistinctDecks = 1 };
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
            if (info.IsPostgres)
            {
                await RebuildAsync(repository);
            }

            var lookup = await repository.GetBoardRolesForNamesAsync(["Sol Ring"], "mainboard", options);
            var role = Assert.Single(lookup["Sol Ring"]);
            if (info.IsPostgres)
            {
                var live = await repository.GetLivePostgresBoardRolesForTestsAsync(["Sol Ring"], "mainboard", options);
                Assert.Equal(Assert.Single(live["Sol Ring"]), role);
            }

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

        await connection.ExecuteAsync("""
            INSERT INTO card_category_deck_archive
                (card_id, canonical_category, board, included_deck_count, fallback_deck_count, included_label_rows)
            VALUES (1, 'land', 'planar deck', 1, 1, 1);
            INSERT INTO card_deck_totals_archive (card_id, board, deck_count)
            VALUES (1, 'planar deck', 1);
            """);
        string[] names = ["Sol Ring", "SOL RING", "Arcane Signet", "Missing Card"];
        if (info.IsPostgres)
        {
            // Why: renaming a live-only input makes any accidental execution of the oracle fail.
            await connection.ExecuteAsync("ALTER TABLE card_category_observations RENAME TO hidden_observations;");
            try
            {
                var empty = await repository.GetBoardRolesForNamesAsync(names, "mainboard");
                Assert.Equal(3, empty.Count);
                Assert.All(empty.Values, roles => Assert.Empty(roles));
            }
            finally
            {
                await connection.ExecuteAsync("ALTER TABLE hidden_observations RENAME TO card_category_observations;");
            }

            var build = await RebuildAsync(repository);
            Assert.Equal(67, build.RangesTotal);
            Assert.Equal(build.RangesTotal, build.RangesDone);
        }

        var defaults = BoardRoleDefaults.Options;
        var loose = defaults with { MinimumDistinctDecks = 1, MinimumRoleShare = 0, MaximumRolesPerCard = 20 };
        var main = await ReadAsync(" MAINBOARD ", defaults);
        var extended = await ReadAsync("mainboard", defaults with { MaximumRolesPerCard = 20 });
        var maybe = await ReadAsync("maybeboard", defaults);
        var archiveOnly = await ReadAsync("planar deck", loose);
        var all = await ReadAsync("mainboard", loose);
        var tight = await ReadAsync("mainboard", loose with { MinimumRoleShare = 0.23 });

        Assert.Equal(new BoardCategoryRole("land", 1, 1), Assert.Single(archiveOnly["Sol Ring"]));
        Assert.Equal(new[] { "alpha", "beta", "draw", "zeta", "tutor", "flex" },
            all["Sol Ring"].Select(role => role.CanonicalRole));
        Assert.Contains(new BoardCategoryRole("flex", 1, 20), all["Sol Ring"]);
        Assert.Contains(new BoardCategoryRole("rare role", 5, 200), all["Arcane Signet"]);
        Assert.Equal(new[] { "alpha", "beta", "draw", "zeta" }, tight["Sol Ring"].Select(role => role.CanonicalRole));
        Assert.Empty(tight["Arcane Signet"]);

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

        return new[]
            {
                ("main", main), ("extended", extended), ("maybe", maybe),
                ("archive", archiveOnly), ("loose", all), ("tight", tight)
            }
            .SelectMany(lookup => lookup.Item2.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .SelectMany(pair => pair.Value.Select(role => (lookup.Item1, pair.Key, role))))
            .ToArray();

        async Task<IReadOnlyDictionary<string, IReadOnlyList<BoardCategoryRole>>> ReadAsync(string board, CategoryLookupOptions options)
        {
            var summary = await repository.GetBoardRolesForNamesAsync(names, board, options);
            if (info.IsPostgres)
            {
                var live = await repository.GetLivePostgresBoardRolesForTestsAsync(names, board, options);
                Assert.Equal(live.Keys, summary.Keys);
                foreach (var pair in live)
                {
                    Assert.Equal(pair.Value.ToArray(), summary[pair.Key].ToArray());
                }
            }

            return summary;
        }
    }

    internal static async Task<BoardRoleSummaryBuildRecord> RebuildAsync(CategoryKnowledgeRepository repository)
    {
        await using var handle = Assert.IsType<BoardRoleSummaryBuildHandle>(await repository.BeginBoardRoleSummaryBuildAsync());
        var outcome = await repository.RunBoardRoleSummaryBuildAsync(handle, null, new() { DecksPerRange = 3 });
        var record = Assert.IsType<BoardRoleSummaryBuildRecord>(outcome.Record);
        Assert.True(record.Status == BoardRoleSummaryBuildStatus.Succeeded, record.ErrorText);
        return record;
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
                (1, 'mainboard', 'Tutor', 4), (1, 'mainboard', 'Flex', 1), (1, 'mainboard', 'Artifacts', 5),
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
