using System.Data.Common;
using Dapper;
using DeckFlow.Core.Normalization;
using DeckFlow.Core.Storage;
using static DeckFlow.Core.Knowledge.ArchiveManifestSubtraction;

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
    private const string Observations = "card_category_observations";
    private const string Totals = "card_deck_totals";
    private const string Manifests = "deck_category_archive_manifest";
    private const string Summary = "card_category_summary";
    private const string Qualified = "card_category_qualified";
    private const string Queue = "deck_queue";

    internal static IReadOnlyList<string> HandledTables { get; } =
    [
        Observations,
        Totals,
        CategoryArchive,
        CategoryDeckArchive,
        DeckTotalsArchive,
        Manifests,
        Summary,
        Qualified,
        Queue,
    ];

    private readonly bool _isPostgres = connectionInfo.IsPostgres;

    internal Action? BeforeQualifiedPurge { get; init; }

    /// <summary>Receives purge progress messages. Leave unset to run silently.</summary>
    public Action<string>? Progress { get; init; }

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
            var purge = new PurgeTransaction(connection, transaction, _isPostgres, cancellationToken, Progress);
            if (_isPostgres)
            {
                await purge.ExecuteAsync("SET LOCAL lock_timeout = '5s';").ConfigureAwait(false);
            }

            Progress?.Invoke("Reading eligibility");
            var (ids, skipped) = await purge.ReadEligibilityAsync(lists).ConfigureAwait(false);
            Progress?.Invoke($"Eligibility: {ids.Length} eligible, {skipped.Length} skipped");
            var residualCounts = Array.Empty<NonDeckCardPurgeResidual>();
            var fingerprints = 0;
            var manifests = 0;
            var emptyManifests = 0;
            var leftovers = 0;
            if (ids.Length > 0)
            {
                Progress?.Invoke("Reading residual counts");
                residualCounts = await purge.ReadResidualCountsAsync(ids).ConfigureAwait(false);
                Progress?.Invoke("Reading decks for fingerprints");
                fingerprints = await purge.FillFingerprintsAsync(ids).ConfigureAwait(false);
                Progress?.Invoke("Scanning archive manifests");
                (manifests, emptyManifests, leftovers) = await purge.RewriteArchiveAsync(ids).ConfigureAwait(false);
                await purge.PurgeLiveAsync(ids).ConfigureAwait(false);
                await purge.PurgeDerivedAsync(ids, BeforeQualifiedPurge).ConfigureAwait(false);
            }

            var report = new NonDeckCardFactPurgeReport(lists.NamesSha256, lists.RealCollisionsSha256, ids, skipped,
                residualCounts, purge.TableCounts, fingerprints, manifests, emptyManifests, leftovers);
            if (mode == NonDeckCardFactPurgeMode.DryRun)
            {
                Progress?.Invoke("Rolling back (dry run)");
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                Progress?.Invoke("Verifying expected report");
                VerifyExpectedReport(report, expectedReport!);
                Progress?.Invoke("Committing");
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            return report;
        }
        catch
        {
            try
            {
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception rollbackException)
            {
                // Why: A broken connection can make rollback fail, and the purge failure must remain visible.
                try
                {
                    Progress?.Invoke($"Rollback failed: {rollbackException.GetType().Name}: {rollbackException.Message}");
                }
                catch
                {
                    // A failing progress callback must also preserve the purge failure.
                }
            }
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
        DbConnection connection, DbTransaction transaction, bool isPostgres, CancellationToken cancellationToken,
        Action<string>? progress)
    {
        private const int QueueBatchSize = 500;
        private const int ManifestProgressInterval = 1000;

        public SortedDictionary<string, NonDeckCardPurgeTableCount> TableCounts { get; } =
            new(HandledTables.ToDictionary(table => table, _ => new NonDeckCardPurgeTableCount(0, 0)),
                StringComparer.Ordinal);

        private string CardMembership => isPostgres ? "= ANY(@ids)" : "IN @ids";

        public async Task<(long[] Eligible, NonDeckCardPurgeSkip[] Skipped)> ReadEligibilityAsync(NonDeckCardLists lists)
        {
            var keys = lists.Names.Select(CardNormalizer.Normalize).Distinct(StringComparer.Ordinal).ToArray();
            var collisions = lists.RealCollisions.Select(CardNormalizer.Normalize).ToHashSet(StringComparer.Ordinal);
            var keyMembership = isPostgres ? "= ANY(@keys)" : "IN @keys";
            var evidence = await connection.QueryAsync<CardEvidence>(Command($"""
                SELECT {CardCategoryRepository.IntegerProjection("c.id", "CardId", isPostgres)}, c.normalized_card_name AS NormalizedName, o.card_name AS ObservedName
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
                SELECT {CardCategoryRepository.IntegerProjection("c.id", "CardId", isPostgres)},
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
            var affectedDecks = (await connection.QueryAsync<long>(Command($"""
                SELECT DISTINCT q.id FROM deck_queue q
                JOIN sources s ON s.deck_queue_id = q.id
                JOIN (
                    SELECT source_id FROM card_category_observations WHERE card_id {CardMembership}
                    UNION SELECT source_id FROM card_deck_totals WHERE card_id {CardMembership}
                ) affected ON affected.source_id = s.id
                WHERE q.retention_core_fingerprint IS NULL AND SUBSTR(s.source, 1, @livePrefixLength) = @livePrefix
                ORDER BY q.id;
                """, new { ids, livePrefix, livePrefixLength = livePrefix.Length })).ConfigureAwait(false)).AsList();
            progress?.Invoke($"Fingerprints: {affectedDecks.Count} affected decks");
            var filled = 0;
            var processed = 0;
            foreach (var batch in affectedDecks.Chunk(QueueBatchSize))
            {
                var sources = await CardCategoryRepository.ReadRetentionLiveSourcesAsync(connection, transaction, batch,
                    isPostgres, cancellationToken).ConfigureAwait(false);
                var cores = await CardCategoryRepository.ReadStoredRetentionCoresAsync(connection, transaction, batch, sources,
                    isPostgres, cancellationToken).ConfigureAwait(false);
                var fingerprints = batch.Select(deckId => cores[deckId].ComputeFingerprint()).ToArray();
                filled += await WriteFingerprintsAsync(batch, fingerprints).ConfigureAwait(false);

                processed += batch.Length;
                progress?.Invoke($"[Fingerprints: {processed}/{affectedDecks.Count}]");
            }

            Record(Queue, updated: filled);
            progress?.Invoke($"Fingerprints complete: {filled} filled");
            return filled;
        }

        private async Task<int> WriteFingerprintsAsync(long[] deckQueueIds, string[] fingerprints)
        {
            if (isPostgres)
            {
                return await ExecuteAsync("""
                    UPDATE deck_queue AS q SET retention_core_fingerprint = batch.fingerprint
                    FROM unnest(@deckQueueIds, @fingerprints) AS batch(deck_queue_id, fingerprint)
                    WHERE q.id = batch.deck_queue_id AND q.retention_core_fingerprint IS NULL;
                    """, new { deckQueueIds, fingerprints }).ConfigureAwait(false);
            }

            var updated = 0;
            for (var i = 0; i < deckQueueIds.Length; i++)
            {
                updated += await ExecuteAsync(
                    "UPDATE deck_queue SET retention_core_fingerprint = @fingerprint WHERE id = @deckQueueId AND retention_core_fingerprint IS NULL;",
                    new { deckQueueId = deckQueueIds[i], fingerprint = fingerprints[i] }).ConfigureAwait(false);
            }
            return updated;
        }

        public async Task<(int Rewritten, int Empty, int Leftovers)> RewriteArchiveAsync(long[] ids)
        {
            var eligible = ids.ToHashSet();
            var pending = new List<ManifestRewrite>();
            var simulation = await ArchiveManifestSimulation.ReadAsync(connection, transaction, ids, isPostgres, cancellationToken)
                .ConfigureAwait(false);
            var scanned = 0L;
            // Why: The streaming reader owns the connection until the scan completes, so writes are deferred.
            await foreach (var stored in connection.QueryUnbufferedAsync<StoredManifest>($"""
                SELECT {CardCategoryRepository.IntegerProjection("deck_queue_id", "DeckQueueId", isPostgres)}, format_version AS FormatVersion, payload AS Payload
                FROM deck_category_archive_manifest WHERE deck_queue_id > @minimumDeckQueueId
                ORDER BY deck_queue_id;
                """, new { minimumDeckQueueId = long.MinValue }, transaction)
                .WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                scanned++;
                var manifest = DeckCategoryArchiveManifest.Decode(stored.FormatVersion, stored.Payload);
                if (manifest.Observations.Any(row => eligible.Contains(row.CardId))
                    || manifest.Totals.Any(row => eligible.Contains(row.CardId))
                    || manifest.Contributions.Any(row => eligible.Contains(row.CardId)))
                {
                    var filtered = new DeckCategoryArchiveManifest(
                        manifest.Observations.Where(row => !eligible.Contains(row.CardId)).ToArray(),
                        manifest.Totals.Where(row => !eligible.Contains(row.CardId)).ToArray(),
                        manifest.Contributions.Where(row => !eligible.Contains(row.CardId)).ToArray());
                    simulation.Subtract(manifest, stored.DeckQueueId, eligible.Contains);
                    pending.Add(new ManifestRewrite(stored.DeckQueueId, filtered.Encode(),
                        filtered.Observations.Count == 0 && filtered.Totals.Count == 0 && filtered.Contributions.Count == 0));
                }

                if (progress is not null && scanned % ManifestProgressInterval == 0)
                {
                    progress($"[Archive scan: {scanned}/?] {pending.Count} affected");
                }
            }

            var rewritten = 0;
            var empty = 0;
            var processed = 0;
            foreach (var batch in pending.Chunk(QueueBatchSize))
            {
                var (changed, changedToEmpty) = await WriteManifestBatchAsync(batch).ConfigureAwait(false);
                rewritten += changed;
                empty += changedToEmpty;
                processed += batch.Length;
                progress?.Invoke($"[Archive manifests: {processed}/{pending.Count}]");
            }

            progress?.Invoke($"Archive manifests complete: {scanned} scanned, {rewritten} rewritten");
            Record(Manifests, updated: rewritten);
            var leftovers = 0;
            foreach (var table in new[] { CategoryArchive, CategoryDeckArchive, DeckTotalsArchive })
            {
                var (updated, deleted) = simulation.GetCounts(table);
                Record(table, updated: updated, deleted: deleted);
                // Why: The bulk DELETE includes rows already counted as exhausted by the simulation.
                var affected = await DeleteFactRowsAsync(table, ids).ConfigureAwait(false);
                var unexpected = affected - deleted;
                RecordFactDeletion(table, unexpected);
                leftovers += unexpected;
            }
            return (rewritten, empty, leftovers);
        }

        private async Task<(int Rewritten, int Empty)> WriteManifestBatchAsync(IReadOnlyList<ManifestRewrite> batch)
        {
            if (isPostgres)
            {
                var deckQueueIds = batch.Select(row => row.DeckQueueId).ToArray();
                var payloads = batch.Select(row => row.Payload).ToArray();
                var emptyIds = batch.Where(row => row.IsEmpty).Select(row => row.DeckQueueId).ToHashSet();
                var updatedIds = (await connection.QueryAsync<long>(Command("""
                    UPDATE deck_category_archive_manifest AS m SET payload = batch.payload
                    FROM unnest(@deckQueueIds, @payloads) AS batch(deck_queue_id, payload)
                    WHERE m.deck_queue_id = batch.deck_queue_id
                    RETURNING m.deck_queue_id;
                    """, new { deckQueueIds, payloads })).ConfigureAwait(false)).AsList();
                return (updatedIds.Count, updatedIds.Count(emptyIds.Contains));
            }

            var rewritten = 0;
            var empty = 0;
            foreach (var row in batch)
            {
                var changed = await ExecuteAsync(
                    "UPDATE deck_category_archive_manifest SET payload = @payload WHERE deck_queue_id = @deckQueueId;",
                    new { deckQueueId = row.DeckQueueId, payload = row.Payload }).ConfigureAwait(false);
                rewritten += changed;
                if (row.IsEmpty)
                {
                    empty += changed;
                }
            }
            return (rewritten, empty);
        }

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
                Record(Queue, updated: updated);
                progress?.Invoke($"{Queue} markers: {batch.Length} decks, {updated} updated");
            }
        }

        public async Task PurgeDerivedAsync(long[] ids, Action? beforeQualifiedPurge)
        {
            await DeleteFactsAsync(Summary, ids).ConfigureAwait(false);
            beforeQualifiedPurge?.Invoke();
            await DeleteFactsAsync(Qualified, ids).ConfigureAwait(false);
        }

        private async Task DeleteFactsAsync(string table, long[] ids)
        {
            var affected = await DeleteFactRowsAsync(table, ids).ConfigureAwait(false);
            RecordFactDeletion(table, affected);
        }

        private Task<int> DeleteFactRowsAsync(string table, long[] ids) =>
            ExecuteAsync($"DELETE FROM {table} WHERE card_id {CardMembership};", new { ids });

        private void RecordFactDeletion(string table, int deleted)
        {
            Record(table, deleted: deleted);
            progress?.Invoke($"{table}: {deleted} deleted");
        }

        private void Record(string table, int deleted = 0, int updated = 0)
        {
            var count = TableCounts[table];
            TableCounts[table] = count with { Deleted = count.Deleted + deleted, Updated = count.Updated + updated };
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

        private sealed record ManifestRewrite(long DeckQueueId, byte[] Payload, bool IsEmpty);

        private sealed class StoredManifest
        {
            public long DeckQueueId { get; init; }
            public int FormatVersion { get; init; }
            public byte[] Payload { get; init; } = [];
        }
    }
}
