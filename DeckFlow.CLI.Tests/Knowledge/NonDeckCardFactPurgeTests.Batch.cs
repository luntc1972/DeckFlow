using System.Data.Common;
using Dapper;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Storage;
using static DeckFlow.Core.Knowledge.ArchiveManifestSubtraction;

namespace DeckFlow.Core.Tests.Knowledge;

public sealed partial class NonDeckCardFactPurgeTests
{
    /// <summary>Compares guarded archive subtraction and simulation on SQLite.</summary>
    [Fact]
    public Task SQLite_ArchiveSimulationMatchesSql() => WithDatabaseAsync(false, VerifyArchiveSimulationAsync);

    /// <summary>Compares guarded archive subtraction and simulation on PostgreSQL.</summary>
    [CreatorSuppressionPostgresFact]
    public Task Postgres_ArchiveSimulationMatchesSql() => WithDatabaseAsync(true, VerifyArchiveSimulationAsync);

    /// <summary>Compares batched and individual retention core reads on SQLite.</summary>
    [Fact]
    public Task SQLite_BatchedRetentionCoresMatchIndividualReads() => WithDatabaseAsync(false, VerifyBatchedRetentionCoresAsync);

    /// <summary>Compares batched and individual retention core reads on PostgreSQL.</summary>
    [CreatorSuppressionPostgresFact]
    public Task Postgres_BatchedRetentionCoresMatchIndividualReads() => WithDatabaseAsync(true, VerifyBatchedRetentionCoresAsync);

    /// <summary>Verifies archive exhaustion and leftover counts on SQLite.</summary>
    [Fact]
    public Task SQLite_ArchiveReportCountsExhaustionAndLeftovers() => WithDatabaseAsync(false, VerifyArchiveReportCountsAsync);

    /// <summary>Verifies archive exhaustion and leftover counts on PostgreSQL.</summary>
    [CreatorSuppressionPostgresFact]
    public Task Postgres_ArchiveReportCountsExhaustionAndLeftovers() => WithDatabaseAsync(true, VerifyArchiveReportCountsAsync);

    private static async Task VerifyArchiveReportCountsAsync(DbConnection connection, RelationalDatabaseConnection info, string directory)
    {
        var fixture = await SeedPurgeAsync(connection, info);
        // Why: Move the fixture's residual counts to keys the manifests never touch so both kinds of deletes are reported.
        await connection.ExecuteAsync("""
            UPDATE card_deck_totals_archive SET deck_count = deck_count - 1 WHERE card_id = @TokenId;
            UPDATE card_category_archive SET raw_rows = raw_rows - 1 WHERE card_id = @TokenId;
            UPDATE card_category_deck_archive SET included_deck_count = included_deck_count - 1 WHERE card_id = @TokenId;
            INSERT INTO card_deck_totals_archive VALUES (@TokenId, 'sideboard', 1);
            INSERT INTO card_category_archive VALUES (@TokenId, 'Ramp', 'sideboard', 1);
            INSERT INTO card_category_deck_archive VALUES (@TokenId, 'Ramp', 'sideboard', 1, 0, 0);
            """, new { fixture.TokenId });

        var report = await new NonDeckCardFactPurge(info).RunAsync(connection, LoadLists(directory), NonDeckCardFactPurgeMode.DryRun);

        Assert.Equal(3, report.ArchiveLeftoversDeleted);
        foreach (var table in new[] { DeckTotalsArchive, CategoryArchive, CategoryDeckArchive })
        {
            Assert.Equal(2, report.TableCounts[table].Updated);
            Assert.Equal(2, report.TableCounts[table].Deleted);
        }
    }

    private static async Task VerifyArchiveSimulationAsync(DbConnection connection, RelationalDatabaseConnection info, string _)
    {
        const long eligible = 1;
        const long excluded = 2;
        const long otherEligible = 3;
        var tables = new[] { DeckTotalsArchive, CategoryArchive, CategoryDeckArchive };

        // Why: Each error case starts from the state produced by the same successful manifest sequence.
        foreach (var failure in new[] { "none", "insufficient", "missing", "negative", "order" })
        {
            await using var transaction = await connection.BeginTransactionAsync();
            Task<int> ExecuteAsync(string sql, object parameters) => connection.ExecuteAsync(sql, parameters, transaction);
            await connection.ExecuteAsync("""
                INSERT INTO card_deck_totals_archive VALUES (1, 'mainboard', 2), (1, 'sideboard', 1), (1, 'maybeboard', 0), (2, 'mainboard', 9);
                INSERT INTO card_category_archive VALUES (1, 'Ramp', 'mainboard', 2), (2, 'Ramp', 'mainboard', 9);
                INSERT INTO card_category_deck_archive VALUES (1, 'Ramp', 'mainboard', 2, 1, 3), (2, 'Ramp', 'mainboard', 9, 9, 9);
                """, transaction: transaction);
            var simulation = await ArchiveManifestSimulation.ReadAsync(connection, transaction, [eligible, otherEligible], info.IsPostgres, default);
            var sqlCounts = tables.ToDictionary(table => table, _ => (Updated: 0, Deleted: 0));
            bool IncludeCard(long cardId) => cardId is eligible or otherEligible;

            DeckCategoryArchiveManifest[] manifests =
            [
                new([(eligible, "Ramp", "mainboard", 9), (excluded, "missing", "mainboard", 1)],
                    [(eligible, "mainboard", 0), (eligible, "maybeboard", 0), (excluded, "missing", -1)], [(eligible, "Ramp", "mainboard", 0, 0, 0)]),
                new([(eligible, "Ramp", "mainboard", 9)], [(eligible, "mainboard", 1)], [(eligible, "Ramp", "mainboard", 1, 1, 2)]),
                new([], [(eligible, "mainboard", 1)], [(eligible, "Ramp", "mainboard", 1, 0, 1)]),
                new([], [(eligible, "mainboard", 0)], [(eligible, "Ramp", "mainboard", 0, 0, 0)]),
            ];
            long deckQueueId = 0;
            foreach (var manifest in manifests)
            {
                deckQueueId++;
                simulation.Subtract(manifest, deckQueueId, IncludeCard);
                await SubtractAsync(manifest, deckQueueId, ExecuteAsync, guard: true, includeCard: IncludeCard,
                    onCounts: (table, updated, deleted) =>
                    {
                        var previous = sqlCounts[table];
                        sqlCounts[table] = (previous.Updated + updated, previous.Deleted + deleted);
                    });
            }

            if (failure != "none")
            {
                DeckCategoryArchiveManifest corrupt = failure switch
                {
                    "insufficient" => new([], [(eligible, "sideboard", 2)], []),
                    "missing" => new([(eligible, "Ramp", "mainboard", 0)], [], [(eligible, "Ramp", "mainboard", 1, 0, 0)]),
                    "negative" => new([], [], [(eligible, "Ramp", "mainboard", 0, -1, 1)]),
                    _ => new([(eligible, "missing", "mainboard", 1)],
                        [(otherEligible, "mainboard", 1), (eligible, "mainboard", 1)], []),
                };
                var simulatedDrift = Assert.Throws<InvalidOperationException>(() => simulation.Subtract(corrupt, 5, IncludeCard));
                var sqlDrift = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    SubtractAsync(corrupt, 5, ExecuteAsync, guard: true, includeCard: IncludeCard));
                Assert.Equal(sqlDrift.Message, simulatedDrift.Message);
                var expectedTable = failure switch
                {
                    "missing" => CategoryArchive,
                    "negative" => CategoryDeckArchive,
                    _ => DeckTotalsArchive,
                };
                Assert.Equal($"Archive aggregate drift in {expectedTable} for deck_queue_id 5, card_id {eligible}.", simulatedDrift.Message);
            }

            var sqlState = await ArchiveManifestSimulation.ReadAsync(connection, transaction, [eligible, otherEligible], info.IsPostgres, default);
            Assert.Equal((4, 2), simulation.GetCounts(DeckTotalsArchive));
            Assert.Equal((2, 1), simulation.GetCounts(CategoryArchive));
            Assert.Equal((3, 1), simulation.GetCounts(CategoryDeckArchive));
            foreach (var table in tables)
            {
                Assert.Equal(sqlCounts[table], simulation.GetCounts(table));
                Assert.Equal(sqlState.GetRows(table).ToArray(), simulation.GetRows(table).ToArray());
                Assert.Equal(1, await connection.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM {table} WHERE card_id = @excluded;",
                    new { excluded }, transaction));
            }

            await transaction.RollbackAsync();
        }
    }

    private static async Task VerifyBatchedRetentionCoresAsync(DbConnection connection, RelationalDatabaseConnection info, string _)
    {
        var repository = new CategoryKnowledgeRepository(info);
        await RetentionReentryTests.SeedLiveDeckAsync(repository, "first", [Entry("Treasure"), Entry("Sol Ring")]);
        await RetentionReentryTests.SeedLiveDeckAsync(repository, "second", [Entry("Sol Ring")]);
        await RetentionReentryTests.SeedLiveDeckAsync(repository, "empty", [Entry("Treasure")]);
        await connection.ExecuteAsync("""
            DELETE FROM card_category_observations WHERE source_id = (SELECT id FROM sources WHERE source = 'archidekt_live:empty');
            DELETE FROM card_deck_totals WHERE source_id = (SELECT id FROM sources WHERE source = 'archidekt_live:empty');
            """);
        await using var transaction = await connection.BeginTransactionAsync();
        var deckIds = (await connection.QueryAsync<long>("SELECT id FROM deck_queue ORDER BY id;", transaction: transaction)).ToArray();
        var sourcesByDeck = await CardCategoryRepository.ReadRetentionLiveSourcesAsync(connection, transaction, deckIds, info.IsPostgres, default);
        var batch = await CardCategoryRepository.ReadStoredRetentionCoresAsync(connection, transaction, deckIds, sourcesByDeck, info.IsPostgres, default);
        Assert.Equal(3, batch.Count);
        foreach (var deckId in deckIds)
        {
            var expected = await CardCategoryRepository.ReadStoredRetentionCoreAsync(connection, transaction, deckId, sourcesByDeck[deckId],
                info.IsPostgres, default);
            Assert.Equal(expected.Observations.OrderBy(row => row.CardId).ThenBy(row => row.Category).ThenBy(row => row.Board),
                batch[deckId].Observations.OrderBy(row => row.CardId).ThenBy(row => row.Category).ThenBy(row => row.Board));
            Assert.Equal(expected.Totals.OrderBy(row => row.CardId).ThenBy(row => row.Board),
                batch[deckId].Totals.OrderBy(row => row.CardId).ThenBy(row => row.Board));
            Assert.Equal(expected.ComputeFingerprint(), batch[deckId].ComputeFingerprint());
        }
        Assert.Single(batch.Values, core => !core.Observations.Any() && !core.Totals.Any());
    }
}
