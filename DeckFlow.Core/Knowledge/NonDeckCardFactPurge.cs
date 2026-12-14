using System.Data.Common;
using Dapper;
using DeckFlow.Core.Normalization;
using DeckFlow.Core.Storage;

namespace DeckFlow.Core.Knowledge;

/// <summary>Controls whether the purge is rolled back or committed after matching the expected report.</summary>
public enum NonDeckCardFactPurgeMode
{
    /// <summary>Calculates the purge report and rolls back the transaction.</summary>
    DryRun,

    /// <summary>Commits the purge if the report matches the expected report.</summary>
    Apply,
}

/// <summary>Removes historical non-deck card facts using the caller's open connection.</summary>
/// <param name="connectionInfo">Identifies the database provider used by the open connection.</param>
public sealed class NonDeckCardFactPurge(RelationalDatabaseConnection connectionInfo)
{
    private readonly bool _isPostgres = connectionInfo.IsPostgres;

    internal Action? BeforeQualifiedPurge { get; init; }

    /// <summary>Runs the purge. Apply requires an expected report and exclusive access by the caller.</summary>
    public async Task<NonDeckCardFactPurgeReport> RunAsync(
        DbConnection connection,
        NonDeckCardLists lists,
        NonDeckCardFactPurgeMode mode,
        NonDeckCardFactPurgeReport? expectedReport = null,
        CancellationToken cancellationToken = default)
    {
        if (mode is not (NonDeckCardFactPurgeMode.DryRun or NonDeckCardFactPurgeMode.Apply))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }
        if (mode == NonDeckCardFactPurgeMode.Apply)
        {
            ArgumentNullException.ThrowIfNull(expectedReport);
        }

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var purge = new PurgeTransaction(connection, transaction, _isPostgres, cancellationToken);
            if (_isPostgres)
            {
                await purge.ExecuteAsync("SET LOCAL lock_timeout = '5s';").ConfigureAwait(false);
            }

            var (ids, skipped) = await purge.ReadEligibilityAsync(lists).ConfigureAwait(false);
            var residualCounts = Array.Empty<NonDeckCardPurgeResidual>();
            var fingerprints = 0;
            var manifests = 0;
            var emptyManifests = 0;
            var leftovers = 0;
            if (ids.Length > 0)
            {
                residualCounts = await purge.ReadResidualCountsAsync(ids).ConfigureAwait(false);
                fingerprints = await purge.FillFingerprintsAsync(ids).ConfigureAwait(false);
                (manifests, emptyManifests, leftovers) = await purge.RewriteArchiveAsync(ids).ConfigureAwait(false);
                await purge.PurgeLiveAsync(ids).ConfigureAwait(false);
                await purge.PurgeDerivedAsync(ids, BeforeQualifiedPurge).ConfigureAwait(false);
            }

            var report = new NonDeckCardFactPurgeReport(lists.NamesSha256, lists.RealCollisionsSha256, ids, skipped,
                residualCounts, purge.TableCounts, fingerprints, manifests, emptyManifests, leftovers);
            if (mode == NonDeckCardFactPurgeMode.DryRun)
            {
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                VerifyExpectedReport(report, expectedReport!);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            return report;
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private static void VerifyExpectedReport(NonDeckCardFactPurgeReport report, NonDeckCardFactPurgeReport expected)
    {
        if (!string.Equals(report.NamesSha256, expected.NamesSha256, StringComparison.Ordinal) ||
            !string.Equals(report.RealCollisionsSha256, expected.RealCollisionsSha256, StringComparison.Ordinal) ||
            expected.EligibleCardIds is null || !report.EligibleCardIds.ToHashSet().SetEquals(expected.EligibleCardIds))
        {
            throw new InvalidOperationException("The eligible card IDs or list hashes differ from the expected purge report.");
        }
    }

    private sealed class PurgeTransaction(
        DbConnection connection, DbTransaction transaction, bool isPostgres, CancellationToken cancellationToken)
    {
        private const string Observations = "card_category_observations";
        private const string Totals = "card_deck_totals";
        private const string CategoryArchive = "card_category_archive";
        private const string CategoryDeckArchive = "card_category_deck_archive";
        private const string DeckTotalsArchive = "card_deck_totals_archive";
        private const string Manifests = "deck_category_archive_manifest";
        private const string Summary = "card_category_summary";
        private const string Qualified = "card_category_qualified";
        private const string Queue = "deck_queue";
        private const int QueueBatchSize = 500;

        public SortedDictionary<string, NonDeckCardPurgeTableCount> TableCounts { get; } = new(StringComparer.Ordinal)
        {
            [Observations] = new(0, 0),
            [Totals] = new(0, 0),
            [CategoryArchive] = new(0, 0),
            [CategoryDeckArchive] = new(0, 0),
            [DeckTotalsArchive] = new(0, 0),
            [Manifests] = new(0, 0),
            [Summary] = new(0, 0),
            [Qualified] = new(0, 0),
            [Queue] = new(0, 0),
        };

        private string CardMembership => isPostgres ? "= ANY(@ids)" : "IN @ids";

        private string IntegerProjection(string column, string alias) =>
            isPostgres ? $"CAST({column} AS BIGINT) AS {alias}" : $"{column} AS {alias}";

        public async Task<(long[] Eligible, NonDeckCardPurgeSkip[] Skipped)> ReadEligibilityAsync(NonDeckCardLists lists)
        {
            var keys = lists.Names.Select(CardNormalizer.Normalize).Distinct(StringComparer.Ordinal).ToArray();
            var collisions = lists.RealCollisions.Select(CardNormalizer.Normalize).ToHashSet(StringComparer.Ordinal);
            var keyMembership = isPostgres ? "= ANY(@keys)" : "IN @keys";
            var evidence = await connection.QueryAsync<CardEvidence>(Command($"""
                SELECT {IntegerProjection("c.id", "CardId")}, c.normalized_card_name AS NormalizedName, o.card_name AS ObservedName
                FROM cards c LEFT JOIN card_category_observations o ON o.card_id = c.id
                WHERE c.normalized_card_name {keyMembership}
                GROUP BY c.id, c.normalized_card_name, o.card_name
                ORDER BY c.id;
                """, new { keys })).ConfigureAwait(false);

            var eligible = new List<long>();
            var skipped = new List<NonDeckCardPurgeSkip>();
            foreach (var card in evidence.GroupBy(row => row.CardId))
            {
                if (collisions.Contains(card.First().NormalizedName))
                {
                    skipped.Add(new(card.Key, "E1"));
                }
                else if (card.Any(row => row.ObservedName is null))
                {
                    skipped.Add(new(card.Key, "E3"));
                }
                else if (card.Any(row => !lists.Names.Contains(row.ObservedName!)))
                {
                    skipped.Add(new(card.Key, "E2"));
                }
                else
                {
                    eligible.Add(card.Key);
                }
            }

            return (eligible.ToArray(), skipped.ToArray());
        }

        public async Task<NonDeckCardPurgeResidual[]> ReadResidualCountsAsync(long[] ids)
        {
            var rows = await connection.QueryAsync<ResidualCountsRow>(Command($"""
                SELECT {IntegerProjection("c.id", "CardId")},
                    (SELECT COUNT(*) FROM card_deck_totals t
                        WHERE t.card_id = c.id AND NOT EXISTS
                            (SELECT 1 FROM card_category_observations o WHERE o.card_id = c.id AND o.source_id = t.source_id)) AS TotalsOnlyRows,
                    (SELECT COUNT(*) FROM card_category_archive a WHERE a.card_id = c.id) AS CategoryArchiveRows,
                    (SELECT COUNT(*) FROM card_category_deck_archive a WHERE a.card_id = c.id) AS CategoryDeckArchiveRows,
                    (SELECT COUNT(*) FROM card_deck_totals_archive a WHERE a.card_id = c.id) AS DeckTotalsArchiveRows
                FROM cards c WHERE c.id {CardMembership} ORDER BY c.id;
                """, new { ids })).ConfigureAwait(false);
            return rows.Select(row => new NonDeckCardPurgeResidual(
                row.CardId, row.TotalsOnlyRows, row.CategoryArchiveRows, row.CategoryDeckArchiveRows, row.DeckTotalsArchiveRows)).ToArray();
        }

        public async Task<int> FillFingerprintsAsync(long[] ids)
        {
            var livePrefix = CardCategoryRepository.ArchidektLiveSourcePrefix;
            var affectedDecks = await connection.QueryAsync<long>(Command($"""
                SELECT DISTINCT q.id FROM deck_queue q
                JOIN sources s ON s.deck_queue_id = q.id
                JOIN (
                    SELECT source_id FROM card_category_observations WHERE card_id {CardMembership}
                    UNION SELECT source_id FROM card_deck_totals WHERE card_id {CardMembership}
                ) affected ON affected.source_id = s.id
                WHERE q.retention_core_fingerprint IS NULL AND SUBSTR(s.source, 1, @livePrefixLength) = @livePrefix
                ORDER BY q.id;
                """, new { ids, livePrefix, livePrefixLength = livePrefix.Length })).ConfigureAwait(false);
            var filled = 0;
            foreach (var batch in affectedDecks.Chunk(QueueBatchSize))
            {
                var sources = await CardCategoryRepository.ReadRetentionLiveSourcesAsync(connection, transaction, batch,
                    isPostgres, cancellationToken).ConfigureAwait(false);
                foreach (var deckQueueId in batch)
                {
                    var core = await CardCategoryRepository.ReadStoredRetentionCoreAsync(connection, transaction, deckQueueId,
                        sources.GetValueOrDefault(deckQueueId) ?? [], isPostgres, cancellationToken).ConfigureAwait(false);
                    filled += await ExecuteAsync(
                        "UPDATE deck_queue SET retention_core_fingerprint = @fingerprint WHERE id = @deckQueueId AND retention_core_fingerprint IS NULL;",
                        new { deckQueueId, fingerprint = core.ComputeFingerprint() }).ConfigureAwait(false);
                }
            }

            RecordUpdated(Queue, filled);
            return filled;
        }

        public async Task<(int Rewritten, int Empty, int Leftovers)> RewriteArchiveAsync(long[] ids)
        {
            var eligible = ids.ToHashSet();
            var rewritten = 0;
            var empty = 0;
            var lastDeckQueueId = long.MinValue;
            while (true)
            {
                // Buffer one page so queries and updates can share the same connection without an open reader.
                var page = (await connection.QueryAsync<StoredManifest>(Command($"""
                    SELECT {IntegerProjection("deck_queue_id", "DeckQueueId")}, format_version AS FormatVersion, payload AS Payload
                    FROM deck_category_archive_manifest WHERE deck_queue_id > @lastDeckQueueId
                    ORDER BY deck_queue_id LIMIT 256;
                    """, new { lastDeckQueueId })).ConfigureAwait(false)).AsList();
                if (page.Count == 0)
                {
                    break;
                }

                foreach (var stored in page)
                {
                    var manifest = DeckCategoryArchiveManifest.Decode(stored.FormatVersion, stored.Payload);
                    if (!manifest.Observations.Any(row => eligible.Contains(row.CardId)) &&
                        !manifest.Totals.Any(row => eligible.Contains(row.CardId)) &&
                        !manifest.Contributions.Any(row => eligible.Contains(row.CardId)))
                    {
                        continue;
                    }

                    await SubtractArchiveRowsAsync(stored.DeckQueueId, manifest, eligible).ConfigureAwait(false);
                    var filtered = new DeckCategoryArchiveManifest(
                        manifest.Observations.Where(row => !eligible.Contains(row.CardId)).ToArray(),
                        manifest.Totals.Where(row => !eligible.Contains(row.CardId)).ToArray(),
                        manifest.Contributions.Where(row => !eligible.Contains(row.CardId)).ToArray());
                    var changed = await ExecuteAsync("UPDATE deck_category_archive_manifest SET payload = @payload WHERE deck_queue_id = @deckQueueId;",
                        new { deckQueueId = stored.DeckQueueId, payload = filtered.Encode() }).ConfigureAwait(false);
                    rewritten += changed;
                    if (filtered.Observations.Count == 0 && filtered.Totals.Count == 0 && filtered.Contributions.Count == 0)
                    {
                        empty += changed;
                    }
                }

                lastDeckQueueId = page[^1].DeckQueueId;
            }

            RecordUpdated(Manifests, rewritten);
            var leftovers = await DeleteFactsAsync(CategoryArchive, ids).ConfigureAwait(false)
                + await DeleteFactsAsync(CategoryDeckArchive, ids).ConfigureAwait(false)
                + await DeleteFactsAsync(DeckTotalsArchive, ids).ConfigureAwait(false);
            return (rewritten, empty, leftovers);
        }

        private async Task SubtractArchiveRowsAsync(long deckQueueId, DeckCategoryArchiveManifest manifest, HashSet<long> eligible)
        {
            foreach (var row in manifest.Totals.Where(row => eligible.Contains(row.CardId)))
            {
                if (row.DeckCount < 0)
                {
                    throw ArchiveDrift(deckQueueId, row.CardId, DeckTotalsArchive);
                }

                const string key = "card_id = @CardId AND board = @Board";
                await SubtractAsync(DeckTotalsArchive, key, "deck_count = deck_count - @DeckCount", "deck_count >= @DeckCount",
                    "deck_count <= 0", new { row.CardId, row.Board, row.DeckCount }, deckQueueId, row.CardId, row.DeckCount > 0).ConfigureAwait(false);
            }

            foreach (var row in manifest.Observations.Where(row => eligible.Contains(row.CardId)))
            {
                const string key = "card_id = @CardId AND category = @Category AND board = @Board";
                await SubtractAsync(CategoryArchive, key, "raw_rows = raw_rows - 1", "raw_rows >= 1",
                    "raw_rows <= 0", new { row.CardId, row.Category, row.Board }, deckQueueId, row.CardId, positive: true).ConfigureAwait(false);
            }

            foreach (var row in manifest.Contributions.Where(row => eligible.Contains(row.CardId)))
            {
                if (row.IncludedDeckCount < 0 || row.FallbackDeckCount < 0 || row.IncludedLabelRows < 0)
                {
                    throw ArchiveDrift(deckQueueId, row.CardId, CategoryDeckArchive);
                }

                const string key = "card_id = @CardId AND canonical_category = @CanonicalCategory AND board = @Board";
                await SubtractAsync(CategoryDeckArchive, key,
                    "included_deck_count = included_deck_count - @IncludedDeckCount, fallback_deck_count = fallback_deck_count - @FallbackDeckCount, included_label_rows = included_label_rows - @IncludedLabelRows",
                    "included_deck_count >= @IncludedDeckCount AND fallback_deck_count >= @FallbackDeckCount AND included_label_rows >= @IncludedLabelRows",
                    "included_deck_count <= 0 AND fallback_deck_count <= 0 AND included_label_rows <= 0",
                    new { row.CardId, row.CanonicalCategory, row.Board, row.IncludedDeckCount, row.FallbackDeckCount, row.IncludedLabelRows },
                    deckQueueId, row.CardId, row.IncludedDeckCount > 0 || row.FallbackDeckCount > 0 || row.IncludedLabelRows > 0).ConfigureAwait(false);
            }
        }

        private async Task SubtractAsync(string table, string key, string subtraction, string sufficient, string exhausted,
            object parameters, long deckQueueId, long cardId, bool positive)
        {
            var changed = await ExecuteAsync($"UPDATE {table} SET {subtraction} WHERE {key} AND {sufficient};", parameters).ConfigureAwait(false);
            if (changed == 0)
            {
                if (positive)
                {
                    throw ArchiveDrift(deckQueueId, cardId, table);
                }
                return;
            }

            RecordUpdated(table, changed);
            var deleted = await ExecuteAsync($"DELETE FROM {table} WHERE {key} AND {exhausted};", parameters).ConfigureAwait(false);
            RecordDeleted(table, deleted);
        }

        private static InvalidOperationException ArchiveDrift(long deckQueueId, long cardId, string table) =>
            new($"Archive aggregate drift in {table} for deck_queue_id {deckQueueId}, card_id {cardId}.");

        public async Task PurgeLiveAsync(long[] ids)
        {
            var livePrefix = CardCategoryRepository.ArchidektLiveSourcePrefix;
            var unaffected = isPostgres ? "<> ALL(@ids)" : "NOT IN @ids";
            var affectedDecks = await connection.QueryAsync<long>(Command($"""
                SELECT DISTINCT s.deck_queue_id FROM sources s
                JOIN card_deck_totals t ON t.source_id = s.id
                WHERE t.card_id {CardMembership} AND s.deck_queue_id IS NOT NULL
                    AND SUBSTR(s.source, 1, @livePrefixLength) = @livePrefix
                    AND NOT EXISTS (
                        SELECT 1 FROM card_deck_totals other WHERE other.source_id = s.id AND other.card_id {unaffected});
                """, new { ids, livePrefix, livePrefixLength = livePrefix.Length })).ConfigureAwait(false);

            await DeleteFactsAsync(Observations, ids).ConfigureAwait(false);
            await DeleteFactsAsync(Totals, ids).ConfigureAwait(false);
            foreach (var batch in affectedDecks.Chunk(QueueBatchSize))
            {
                var updated = await DeckQueueRepository.RecomputeStoredLiveRowsMarkerAsync(connection, transaction, batch,
                    isPostgres, cancellationToken).ConfigureAwait(false);
                RecordUpdated(Queue, updated);
            }
        }

        public async Task PurgeDerivedAsync(long[] ids, Action? beforeQualifiedPurge)
        {
            await DeleteFactsAsync(Summary, ids).ConfigureAwait(false);
            beforeQualifiedPurge?.Invoke();
            await DeleteFactsAsync(Qualified, ids).ConfigureAwait(false);
        }

        private async Task<int> DeleteFactsAsync(string table, long[] ids)
        {
            var deleted = await ExecuteAsync($"DELETE FROM {table} WHERE card_id {CardMembership};", new { ids }).ConfigureAwait(false);
            RecordDeleted(table, deleted);
            return deleted;
        }

        private void RecordUpdated(string table, int affected)
        {
            var count = TableCounts[table];
            TableCounts[table] = count with { Updated = count.Updated + affected };
        }

        private void RecordDeleted(string table, int affected)
        {
            var count = TableCounts[table];
            TableCounts[table] = count with { Deleted = count.Deleted + affected };
        }

        public Task<int> ExecuteAsync(string sql, object? parameters = null) => connection.ExecuteAsync(Command(sql, parameters));

        private CommandDefinition Command(string sql, object? parameters) =>
            new(sql, parameters, transaction: transaction, cancellationToken: cancellationToken);

        private sealed class CardEvidence
        {
            public long CardId { get; init; }
            public string NormalizedName { get; init; } = string.Empty;
            public string? ObservedName { get; init; }
        }

        private sealed class ResidualCountsRow
        {
            public long CardId { get; init; }
            public long TotalsOnlyRows { get; init; }
            public long CategoryArchiveRows { get; init; }
            public long CategoryDeckArchiveRows { get; init; }
            public long DeckTotalsArchiveRows { get; init; }
        }

        private sealed class StoredManifest
        {
            public long DeckQueueId { get; init; }
            public int FormatVersion { get; init; }
            public byte[] Payload { get; init; } = [];
        }
    }
}
