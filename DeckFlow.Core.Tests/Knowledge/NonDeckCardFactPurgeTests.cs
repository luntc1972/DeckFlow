using System.Data.Common;
using System.Text.Json;
using Dapper;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Core.Storage;
using Microsoft.Data.Sqlite;
using Npgsql;

namespace DeckFlow.Core.Tests.Knowledge;

/// <summary>Verifies non-deck card fact purging on SQLite and PostgreSQL.</summary>
public sealed partial class NonDeckCardFactPurgeTests
{
    private static readonly string[] FactTables =
    [
        "card_category_observations", "card_deck_totals", "card_category_archive",
        "card_category_deck_archive", "card_deck_totals_archive", "card_category_summary",
        "card_category_qualified",
    ];

    /// <summary>Verifies that the purge accounts for all schema tables with a card ID column.</summary>
    [Fact]
    public Task SQLite_EveryCardIdTableIsHandledOrExempt() =>
        WithDatabaseAsync(false, async (connection, _, _) =>
        {
            var cardIdTables = await connection.QueryAsync<string>("""
                SELECT t.name
                FROM sqlite_schema AS t
                JOIN pragma_table_info(t.name) AS c
                WHERE t.type = 'table' AND c.name = 'card_id' COLLATE NOCASE
                ORDER BY t.name;
                """);

            // No current exemptions. Document why each future exemption can retain non-deck card references.
            string[] exemptTables = [];
            var unhandledTables = cardIdTables
                .Except(NonDeckCardFactPurge.HandledTables, StringComparer.OrdinalIgnoreCase)
                .Except(exemptTables, StringComparer.OrdinalIgnoreCase);
            Assert.NotEmpty(cardIdTables);
            Assert.Empty(unhandledTables);
        });

    /// <summary>Verifies card eligibility on SQLite.</summary>
    [Fact]
    public Task SQLite_Eligibility() => WithDatabaseAsync(false, VerifyEligibilityAsync);

    /// <summary>Verifies card eligibility on PostgreSQL.</summary>
    [CreatorSuppressionPostgresFact]
    public Task Postgres_Eligibility() => WithDatabaseAsync(true, VerifyEligibilityAsync);

    /// <summary>Verifies fingerprint backfill and retention re-entry on SQLite.</summary>
    [Fact]
    public Task SQLite_FingerprintsAndRetentionReentry() => WithDatabaseAsync(false, VerifyFingerprintsAsync);

    /// <summary>Verifies fingerprint backfill and retention re-entry on PostgreSQL.</summary>
    [CreatorSuppressionPostgresFact]
    public Task Postgres_FingerprintsAndRetentionReentry() => WithDatabaseAsync(true, VerifyFingerprintsAsync);

    /// <summary>Verifies dry-run, apply, and repeat behavior for archive and live purges on SQLite.</summary>
    [Fact]
    public Task SQLite_ArchiveAndLivePurge_DryRunApplyAndRepeat() => WithDatabaseAsync(false, VerifyPurgeAsync);

    [Fact]
    public Task SQLite_ProgressPreservesReportAndFollowsPurgeOrder() => WithDatabaseAsync(false, async (connection, info, directory) =>
    {
        await SeedPurgeAsync(connection, info);
        var lists = LoadLists(directory);
        var expected = await new NonDeckCardFactPurge(info).RunAsync(connection, lists, NonDeckCardFactPurgeMode.DryRun);
        var messages = new List<string>();
        var purge = new NonDeckCardFactPurge(info) { Progress = messages.Add };

        var report = await purge.RunAsync(connection, lists, NonDeckCardFactPurgeMode.DryRun);

        string[] phases = ["Reading eligibility", "Reading decks for fingerprints", "Scanning archive manifests", "Rolling back (dry run)"];
        Assert.NotEmpty(messages);
        Assert.Equal(phases, messages.Where(message => phases.Contains(message)));
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(report));

        messages.Clear();
        await purge.RunAsync(connection, lists, NonDeckCardFactPurgeMode.Apply, expected);
        Assert.Contains("Committing", messages);
    });

    /// <summary>Verifies dry-run, apply, and repeat behavior for archive and live purges on PostgreSQL.</summary>
    [CreatorSuppressionPostgresFact]
    public Task Postgres_ArchiveAndLivePurge_DryRunApplyAndRepeat() => WithDatabaseAsync(true, VerifyPurgeAsync);

    /// <summary>Verifies rollback after report drift or a phase-four failure on SQLite.</summary>
    [Fact]
    public Task SQLite_DriftAndPhaseFourFailureRollBack() => WithDatabaseAsync(false, VerifyRollbackAsync);

    /// <summary>Verifies rollback after report drift or a phase-four failure on PostgreSQL.</summary>
    [CreatorSuppressionPostgresFact]
    public Task Postgres_DriftAndPhaseFourFailureRollBack() => WithDatabaseAsync(true, VerifyRollbackAsync);

    /// <summary>Verifies the original phase-four failure survives a failed rollback on SQLite.</summary>
    [Fact]
    public Task SQLite_RunAsync_WhenRollbackFailsAfterFault_RethrowsOriginalException() =>
        WithDatabaseAsync(false, VerifyRollbackFailureAsync);

    /// <summary>Verifies the original phase-four failure survives a failed rollback on PostgreSQL.</summary>
    [CreatorSuppressionPostgresFact]
    public Task Postgres_RunAsync_WhenRollbackFailsAfterFault_RethrowsOriginalException() =>
        WithDatabaseAsync(true, VerifyRollbackFailureAsync);

    private static async Task VerifyEligibilityAsync(DbConnection connection, RelationalDatabaseConnection info, string directory)
    {
        var repository = new CategoryKnowledgeRepository(info);
        foreach (var name in new[] { "Treasure", "Clue", "Food", "Beast", "Copy" })
        {
            await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, ArchidektApiUrl.BuildUrlSource(name), [Entry(name)]);
        }

        await connection.ExecuteAsync("""
            UPDATE card_category_observations SET card_name = 'treasure' WHERE card_name = 'Treasure';
            INSERT INTO card_category_observations (source_id, card_id, card_name, category, board, count, last_seen_utc)
            SELECT source_id, card_id, 'Unknown live spelling', 'Other', board, count, last_seen_utc
            FROM card_category_observations WHERE card_name = 'Clue';
            DELETE FROM card_category_observations WHERE card_name IN ('Beast', 'Copy');
            DELETE FROM card_deck_totals WHERE card_id = (SELECT id FROM cards WHERE display_name = 'Copy');
            INSERT INTO card_deck_totals_archive (card_id, board, deck_count)
            SELECT id, 'mainboard', 1 FROM cards WHERE display_name = 'Copy';
            UPDATE cards SET display_name = 'Misleading display name' WHERE normalized_card_name = 'treasure';
            """);
        var cards = (await connection.QueryAsync<(string Name, long Id)>("SELECT normalized_card_name, id FROM cards;"))
            .ToDictionary(row => row.Name, row => row.Id);
        var lists = LoadLists(directory, "Treasure\nClue\nFood\nBeast\nCopy\nUnresolved\n", " / Food\n");
        var report = await new NonDeckCardFactPurge(info).RunAsync(connection, lists, NonDeckCardFactPurgeMode.DryRun);

        Assert.Equal(cards["treasure"], Assert.Single(report.EligibleCardIds));
        var skipped = report.SkippedCards.ToDictionary(row => row.CardId, row => row.Reason);
        Assert.Equal(4, skipped.Count);
        Assert.Equal("E2", skipped[cards["clue"]]);
        Assert.Equal("E1", skipped[cards["food"]]);
        Assert.Equal("E3", skipped[cards["beast"]]);
        Assert.Equal("E3", skipped[cards["copy"]]);
    }

    private static async Task VerifyFingerprintsAsync(DbConnection connection, RelationalDatabaseConnection info, string directory)
    {
        var repository = new CategoryKnowledgeRepository(info);
        DeckEntry[] entries = [Entry("Treasure"), Entry("Sol Ring")];
        foreach (var deckId in new[] { "legacy-control", "legacy-purged", "existing-fingerprint" })
        {
            await RetentionReentryTests.SeedLiveDeckAsync(repository, deckId, entries);
        }

        var fullDeck = LegalCommanderDeck.Complete(entries);
        var expectedFingerprint = DeckCategoryCacheWriter.ComputeCoreFingerprint(fullDeck);
        var reducedFingerprint = DeckCategoryCacheWriter.ComputeCoreFingerprint(fullDeck.Where(entry => entry.Name != "Treasure"));
        Assert.NotEqual(expectedFingerprint, reducedFingerprint);
        Assert.Equal(3, await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM deck_queue WHERE retention_core_fingerprint IS NULL;"));

        // The pre-purge archive path must keep reconstructing the original hash for legacy decks.
        await ArchiveAsync(connection, repository, "legacy-control");
        Assert.Equal(expectedFingerprint, await repository.GetRetentionCoreHashAsync("legacy-control"));
        await connection.ExecuteAsync("UPDATE deck_queue SET retention_core_fingerprint = 'existing' WHERE deck_id = 'existing-fingerprint';");

        var lists = LoadLists(directory);
        var purge = new NonDeckCardFactPurge(info);
        var dryRun = await purge.RunAsync(connection, lists, NonDeckCardFactPurgeMode.DryRun);
        var applied = await purge.RunAsync(connection, lists, NonDeckCardFactPurgeMode.Apply, dryRun);
        Assert.Equal(1, applied.FingerprintsFilled);
        Assert.Equal(expectedFingerprint, await ReadFingerprintAsync(connection, "legacy-purged"));
        Assert.Equal("existing", await ReadFingerprintAsync(connection, "existing-fingerprint"));
        Assert.Equal(0, await CountFactsAsync(connection, "card_category_observations", Assert.Single(applied.EligibleCardIds)));

        await ArchiveAsync(connection, repository, "legacy-purged");
        Assert.Equal(expectedFingerprint, await repository.GetRetentionCoreHashAsync("legacy-purged"));
        await repository.AddListingRowsAsync([new ArchidektListingDeck("legacy-purged", DateTimeOffset.Parse("2027-01-01T00:00:00Z"))]);
        var session = new ArchidektDeckCacheSession(repository,
            new RetentionReentryTests.FakeDeckImporter("legacy-purged", entries),
            new RetentionReentryTests.EmptyRecentDecksImporter(), idlePollDelay: TimeSpan.FromMilliseconds(1));
        await session.RunUpdateAsync(TimeSpan.FromSeconds(1), fetchBatchSize: 1);
        Assert.Equal(1, await connection.ExecuteScalarAsync<int>("SELECT skipped FROM deck_queue WHERE deck_id = 'legacy-purged';"));
        Assert.Equal(DeckSkipReasons.Retention, await connection.QuerySingleAsync<string>(
            "SELECT skip_reason FROM deck_queue WHERE deck_id = 'legacy-purged';"));
        Assert.Equal(0, await connection.ExecuteScalarAsync<int>("SELECT has_stored_live_rows FROM deck_queue WHERE deck_id = 'legacy-purged';"));
        Assert.Equal(expectedFingerprint, await repository.GetRetentionCoreHashAsync("legacy-purged"));
    }

    private static async Task VerifyPurgeAsync(DbConnection connection, RelationalDatabaseConnection info, string directory)
    {
        var fixture = await SeedPurgeAsync(connection, info);
        var lists = LoadLists(directory);
        var purge = new NonDeckCardFactPurge(info);
        var before = await SnapshotAsync(connection);
        var realBefore = await SnapshotAsync(connection, fixture.RealId);
        Assert.Equal(1, await connection.ExecuteScalarAsync<int>("SELECT has_stored_live_rows FROM deck_queue WHERE deck_id = 'live';"));
        var report = await purge.RunAsync(connection, lists, NonDeckCardFactPurgeMode.DryRun);
        var reportJson = JsonSerializer.Serialize(report);
        Assert.Equal(before, await SnapshotAsync(connection));
        Assert.Equal(fixture.TokenId, Assert.Single(report.EligibleCardIds));
        Assert.Equal(2, report.ManifestsRewritten);
        Assert.Equal(1, report.ManifestsLeftEmpty);
        Assert.Equal(3, report.ArchiveLeftoversDeleted);
        var residual = Assert.Single(report.ResidualCounts);
        Assert.Equal(1, residual.TotalsOnlyRows);
        Assert.Equal(1, residual.CategoryArchiveRows);
        Assert.Equal(1, residual.CategoryDeckArchiveRows);
        Assert.Equal(1, residual.DeckTotalsArchiveRows);
        foreach (var table in FactTables)
        {
            Assert.True(report.TableCounts[table].Deleted > 0, table);
        }
        foreach (var table in FactTables.Skip(2).Take(3))
        {
            Assert.Equal(2, report.TableCounts[table].Updated);
            Assert.Equal(1, report.TableCounts[table].Deleted);
        }

        var roundTrip = JsonSerializer.Deserialize<NonDeckCardFactPurgeReport>(reportJson)!;
        await Assert.ThrowsAsync<InvalidOperationException>(() => purge.RunAsync(connection, lists,
            NonDeckCardFactPurgeMode.Apply, roundTrip with { EligibleCardIds = [fixture.TokenId + 1] }));
        var changedNames = LoadLists(directory, "Treasure\n\n");
        await Assert.ThrowsAsync<InvalidOperationException>(() => purge.RunAsync(connection, changedNames, NonDeckCardFactPurgeMode.Apply, roundTrip));
        var changedCollisions = LoadLists(directory, collisions: "\n");
        await Assert.ThrowsAsync<InvalidOperationException>(() => purge.RunAsync(connection, changedCollisions, NonDeckCardFactPurgeMode.Apply, roundTrip));
        Assert.Equal(before, await SnapshotAsync(connection));

        var applied = await purge.RunAsync(connection, lists, NonDeckCardFactPurgeMode.Apply, roundTrip with { FingerprintsFilled = -1 });
        Assert.Equal(reportJson, JsonSerializer.Serialize(applied));
        foreach (var table in FactTables)
        {
            Assert.Equal(0, await CountFactsAsync(connection, table, fixture.TokenId));
        }

        Assert.Equal(realBefore, await SnapshotAsync(connection, fixture.RealId));
        var mixed = await ReadManifestAsync(connection, fixture.MixedDeckId);
        Assert.Equal(fixture.MixedBefore.Version, mixed.Version);
        Assert.Equal(fixture.MixedBefore.ArchivedUtc, mixed.ArchivedUtc);
        var original = DeckCategoryArchiveManifest.Decode(fixture.MixedBefore.Version, fixture.MixedBefore.Payload);
        Assert.Equal((original with
        {
            Observations = original.Observations.Where(row => row.CardId == fixture.RealId).ToArray(),
            Totals = original.Totals.Where(row => row.CardId == fixture.RealId).ToArray(),
            Contributions = original.Contributions.Where(row => row.CardId == fixture.RealId).ToArray(),
        }).Encode(), mixed.Payload);
        var empty = await ReadManifestAsync(connection, fixture.TokenDeckId);
        Assert.Equal(fixture.TokenBefore.Version, empty.Version);
        Assert.Equal(fixture.TokenBefore.ArchivedUtc, empty.ArchivedUtc);
        Assert.Equal(new DeckCategoryArchiveManifest([], [], []).Encode(), empty.Payload);
        Assert.Equal(0, await connection.ExecuteScalarAsync<int>("SELECT has_stored_live_rows FROM deck_queue WHERE deck_id = 'live';"));
        Assert.Equal(1, await connection.ExecuteScalarAsync<int>("SELECT has_stored_live_rows FROM deck_queue WHERE deck_id = 'live-mixed';"));
        Assert.Equal(fixture.QueueBefore, await QueueIdentityAsync(connection));
        Assert.Equal(fixture.SourcesBefore, await TableSnapshotAsync(connection, "sources"));
        Assert.Equal(fixture.CardsBefore, await TableSnapshotAsync(connection, "cards"));

        var second = await purge.RunAsync(connection, lists, NonDeckCardFactPurgeMode.DryRun);
        Assert.Empty(second.EligibleCardIds);
        Assert.Equal(0, second.FingerprintsFilled);
        Assert.Equal(0, second.ManifestsRewritten);
        Assert.Equal(0, second.ManifestsLeftEmpty);
        Assert.Equal(0, second.ArchiveLeftoversDeleted);
        Assert.All(second.TableCounts.Values, counts =>
        {
            Assert.Equal(0, counts.Updated);
            Assert.Equal(0, counts.Deleted);
        });
    }

    private static async Task VerifyRollbackFailureAsync(DbConnection connection, RelationalDatabaseConnection info, string directory)
    {
        await SeedPurgeAsync(connection, info);
        var lists = LoadLists(directory);
        var purge = new NonDeckCardFactPurge(info);
        var validReport = await purge.RunAsync(connection, lists, NonDeckCardFactPurgeMode.DryRun);
        var fault = new InvalidOperationException("P4 fault after connection loss");
        var messages = new List<string>();
        var faultingPurge = new NonDeckCardFactPurge(info)
        {
            BeforeQualifiedPurge = () =>
            {
                connection.Close();
                throw fault;
            },
            Progress = messages.Add,
        };

        var surfaced = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            faultingPurge.RunAsync(connection, lists, NonDeckCardFactPurgeMode.Apply, validReport));
        Assert.Same(fault, surfaced);
        Assert.Single(messages, message => message.StartsWith("Rollback failed: ", StringComparison.Ordinal));
    }

    private static async Task VerifyRollbackAsync(DbConnection connection, RelationalDatabaseConnection info, string directory)
    {
        var fixture = await SeedPurgeAsync(connection, info);
        var lists = LoadLists(directory);
        var before = await SnapshotAsync(connection);
        var purge = new NonDeckCardFactPurge(info);
        var validReport = await purge.RunAsync(connection, lists, NonDeckCardFactPurgeMode.DryRun);
        var faultingPurge = new NonDeckCardFactPurge(info) { BeforeQualifiedPurge = () => throw new InvalidOperationException("P4 fault") };
        var injected = await Assert.ThrowsAsync<InvalidOperationException>(() => faultingPurge.RunAsync(connection, lists, NonDeckCardFactPurgeMode.Apply, validReport));
        Assert.Equal("P4 fault", injected.Message);
        Assert.Equal(before, await SnapshotAsync(connection));

        foreach (var corruption in new[]
        {
            "DELETE FROM card_category_archive WHERE card_id = @TokenId;",
            "UPDATE card_category_deck_archive SET included_deck_count = 0, fallback_deck_count = 0, included_label_rows = 0 WHERE card_id = @TokenId;",
        })
        {
            await connection.ExecuteAsync(corruption, new { fixture.TokenId });
            var damaged = await SnapshotAsync(connection);
            var drift = await Assert.ThrowsAsync<InvalidOperationException>(() => purge.RunAsync(connection, lists, NonDeckCardFactPurgeMode.Apply, validReport));
            Assert.Contains($"deck_queue_id {fixture.MixedDeckId}", drift.Message);
            Assert.Contains($"card_id {fixture.TokenId}", drift.Message);
            Assert.Equal(damaged, await SnapshotAsync(connection));
            if (corruption.StartsWith("DELETE", StringComparison.Ordinal))
            {
                await connection.ExecuteAsync("INSERT INTO card_category_archive (card_id, category, board, raw_rows) VALUES (@TokenId, 'Ramp', 'mainboard', 3);", new { fixture.TokenId });
            }
        }
    }

    private static async Task<PurgeFixture> SeedPurgeAsync(DbConnection connection, RelationalDatabaseConnection info)
    {
        var repository = new CategoryKnowledgeRepository(info);
        foreach (var deckId in new[] { "archive-mixed", "archive-token", "live", "live-mixed" })
        {
            await repository.AddDeckIdsAsync([deckId]);
            DeckEntry[] entries = deckId is "archive-mixed" or "live-mixed" ? [Entry("Treasure"), Entry("Sol Ring")] : [Entry("Treasure")];
            await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, $"archidekt_live:{deckId}", entries);
            await repository.MarkDeckProcessedAsync(deckId, "Test Commander", skip: false);
        }

        await repository.RunStoredLiveRowsBackfillBatchAsync(100);
        var mixedDeckId = await ArchiveAsync(connection, repository, "archive-mixed");
        var tokenDeckId = await ArchiveAsync(connection, repository, "archive-token");
        var tokenId = await ReadCardIdAsync(connection, "treasure");
        var realId = await ReadCardIdAsync(connection, "sol ring");
        await DeckCategoryCacheWriter.ReplaceDeckEntriesAsync(repository, "archidekt_url:totals-only", [Entry("Treasure")]);
        await connection.ExecuteAsync("""
            DELETE FROM card_category_observations WHERE source_id = (SELECT id FROM sources WHERE source = 'archidekt_url:totals-only');
            UPDATE card_category_archive SET raw_rows = raw_rows + 1 WHERE card_id = @tokenId;
            UPDATE card_category_deck_archive SET included_deck_count = included_deck_count + 1 WHERE card_id = @tokenId;
            UPDATE card_deck_totals_archive SET deck_count = deck_count + 1 WHERE card_id = @tokenId;
            INSERT INTO card_category_qualified (card_id, category, observation_rows, archived_rows)
            VALUES (@tokenId, 'PurgeFixture', 2, 2), (@realId, 'PurgeFixture', 0, 1);
            """, new { tokenId, realId });
        return new PurgeFixture(tokenId, realId, mixedDeckId, tokenDeckId, await ReadManifestAsync(connection, mixedDeckId),
            await ReadManifestAsync(connection, tokenDeckId), await QueueIdentityAsync(connection), await TableSnapshotAsync(connection, "sources"), await TableSnapshotAsync(connection, "cards"));
    }

    private static async Task<long> ArchiveAsync(DbConnection connection, CategoryKnowledgeRepository repository, string deckId)
    {
        var id = await connection.QuerySingleAsync<long>("SELECT id FROM deck_queue WHERE deck_id = @deckId;", new { deckId });
        Assert.Equal(1, await repository.RemoveStoredDecksAsync([(id, DeckSkipReasons.Retention)]));
        return id;
    }

    private static Task<string?> ReadFingerprintAsync(DbConnection connection, string deckId) => connection.QuerySingleAsync<string?>(
        "SELECT retention_core_fingerprint FROM deck_queue WHERE deck_id = @deckId;", new { deckId });

    private static Task<long> ReadCardIdAsync(DbConnection connection, string name) => connection.QuerySingleAsync<long>(
        "SELECT id FROM cards WHERE normalized_card_name = @name;", new { name });

    private static Task<int> CountFactsAsync(DbConnection connection, string table, long cardId) =>
        connection.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM {table} WHERE card_id = @cardId;", new { cardId });

    private static Task<StoredManifest> ReadManifestAsync(DbConnection connection, long id) => connection.QuerySingleAsync<StoredManifest>(
        "SELECT format_version AS Version, archived_utc AS ArchivedUtc, payload AS Payload FROM deck_category_archive_manifest WHERE deck_queue_id = @id;", new { id });

    private static async Task<string> SnapshotAsync(DbConnection connection, long? cardId = null)
    {
        var tables = cardId is null ? FactTables.Concat(["deck_queue", "deck_category_archive_manifest", "sources", "cards"]) : FactTables;
        var snapshots = new List<string>();
        foreach (var table in tables)
        {
            snapshots.Add(await TableSnapshotAsync(connection, table, cardId));
        }

        return string.Join("\n", snapshots);
    }

    private static async Task<string> TableSnapshotAsync(DbConnection connection, string table, long? cardId = null)
    {
        var filter = cardId is null ? "" : " WHERE card_id = @cardId";
        return SerializeRows(await connection.QueryAsync($"SELECT * FROM {table}{filter};", new { cardId }));
    }

    private static async Task<string> QueueIdentityAsync(DbConnection connection) => SerializeRows(await connection.QueryAsync(
        "SELECT id, content_hash, retention_core_hash FROM deck_queue;"));

    private static string SerializeRows(IEnumerable<dynamic> rows) => string.Join("\n", rows.Cast<IDictionary<string, object>>()
        .Select(row => JsonSerializer.Serialize(row))
        .OrderBy(row => row, StringComparer.Ordinal));

    private static DeckEntry Entry(string name) => new()
    {
        Name = name,
        NormalizedName = CardNormalizer.Normalize(name),
        Quantity = 1,
        Board = "mainboard",
        Category = "Ramp",
    };

    private static NonDeckCardLists LoadLists(string directory, string names = "Treasure\n", string collisions = "")
    {
        File.WriteAllText(Path.Combine(directory, NonDeckCardLists.NamesFileName), names);
        File.WriteAllText(Path.Combine(directory, NonDeckCardLists.RealCollisionsFileName), collisions);
        return NonDeckCardLists.Load(directory);
    }

    private static async Task WithDatabaseAsync(bool postgres, Func<DbConnection, RelationalDatabaseConnection, string, Task> verify)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            if (!postgres)
            {
                var builder = new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory.FullName, "purge.db"), Pooling = false };
                await using var sqlite = new SqliteConnection(builder.ConnectionString);
                await sqlite.OpenAsync();
                var info = new RelationalDatabaseConnection(RelationalDatabaseProvider.Sqlite, builder.ConnectionString);
                await new CategoryKnowledgeRepository(info).EnsureSchemaAsync();
                await verify(sqlite, info, directory.FullName);
                return;
            }

            var schema = $"non_deck_purge_{Guid.NewGuid():N}";
            var connectionString = Environment.GetEnvironmentVariable("DECKFLOW_TEST_POSTGRES")!;
            await using var admin = new NpgsqlConnection(connectionString);
            await admin.OpenAsync();
            await admin.ExecuteAsync($"CREATE SCHEMA {schema};");
            try
            {
                var builder = new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = schema, Pooling = false };
                await using var connection = new NpgsqlConnection(builder.ConnectionString);
                await connection.OpenAsync();
                var info = new RelationalDatabaseConnection(RelationalDatabaseProvider.Postgres, builder.ConnectionString);
                await new CategoryKnowledgeRepository(info).EnsureSchemaAsync();
                await verify(connection, info, directory.FullName);
            }
            finally
            {
                await admin.ExecuteAsync($"DROP SCHEMA {schema} CASCADE;");
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private sealed class StoredManifest
    {
        public int Version { get; init; }
        public string ArchivedUtc { get; init; } = string.Empty;
        public byte[] Payload { get; init; } = [];
    }

    private sealed record PurgeFixture(long TokenId, long RealId, long MixedDeckId, long TokenDeckId, StoredManifest MixedBefore,
        StoredManifest TokenBefore, string QueueBefore, string SourcesBefore, string CardsBefore);
}
