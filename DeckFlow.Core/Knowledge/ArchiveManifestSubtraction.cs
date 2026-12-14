namespace DeckFlow.Core.Knowledge;

internal static class ArchiveManifestSubtraction
{
    internal const string DeckTotalsArchive = "card_deck_totals_archive";
    internal const string CategoryArchive = "card_category_archive";
    internal const string CategoryDeckArchive = "card_category_deck_archive";

    private static readonly TableSubtraction Totals = new(
        DeckTotalsArchive,
        "card_id = @CardId AND board = @Board",
        "deck_count = deck_count - @DeckCount",
        "deck_count >= @DeckCount",
        "deck_count <= 0");

    private static readonly TableSubtraction Observations = new(
        CategoryArchive,
        "card_id = @CardId AND category = @Category AND board = @Board",
        "raw_rows = raw_rows - 1",
        "raw_rows >= 1",
        "raw_rows <= 0");

    private static readonly TableSubtraction Contributions = new(
        CategoryDeckArchive,
        "card_id = @CardId AND canonical_category = @CanonicalCategory AND board = @Board",
        "included_deck_count = included_deck_count - @IncludedDeckCount, " +
        "fallback_deck_count = fallback_deck_count - @FallbackDeckCount, included_label_rows = included_label_rows - @IncludedLabelRows",
        "included_deck_count >= @IncludedDeckCount AND fallback_deck_count >= @FallbackDeckCount AND included_label_rows >= @IncludedLabelRows",
        "included_deck_count <= 0 AND fallback_deck_count <= 0 AND included_label_rows <= 0");

    internal static async Task SubtractAsync(
        DeckCategoryArchiveManifest manifest,
        long deckQueueId,
        Func<string, object, Task<int>> executeAsync,
        bool guard,
        Func<long, bool>? includeCard = null,
        Action? afterTotals = null,
        Action<long, string>? onObservation = null,
        Action<string, int, int>? onCounts = null)
    {
        // Match the archive writer's key order when acquiring row locks.
        foreach (var row in manifest.Totals.Where(row => Includes(row.CardId))
            .OrderBy(row => row.CardId).ThenBy(row => row.Board, StringComparer.Ordinal))
        {
            await SubtractRowAsync(Totals, row.CardId, new { row.CardId, row.Board, row.DeckCount },
                negative: row.DeckCount < 0, positive: row.DeckCount > 0).ConfigureAwait(false);
        }

        afterTotals?.Invoke();

        foreach (var row in manifest.Observations.Where(row => Includes(row.CardId))
            .OrderBy(row => row.CardId).ThenBy(row => row.Category, StringComparer.Ordinal).ThenBy(row => row.Board, StringComparer.Ordinal))
        {
            await SubtractRowAsync(Observations, row.CardId, new { row.CardId, row.Category, row.Board },
                negative: false, positive: true).ConfigureAwait(false);
            onObservation?.Invoke(row.CardId, row.Category);
        }

        foreach (var row in manifest.Contributions.Where(row => Includes(row.CardId))
            .OrderBy(row => row.CardId).ThenBy(row => row.CanonicalCategory, StringComparer.Ordinal).ThenBy(row => row.Board, StringComparer.Ordinal))
        {
            await SubtractRowAsync(Contributions, row.CardId,
                new { row.CardId, row.CanonicalCategory, row.Board, row.IncludedDeckCount, row.FallbackDeckCount, row.IncludedLabelRows },
                negative: row.IncludedDeckCount < 0 || row.FallbackDeckCount < 0 || row.IncludedLabelRows < 0,
                positive: row.IncludedDeckCount > 0 || row.FallbackDeckCount > 0 || row.IncludedLabelRows > 0).ConfigureAwait(false);
        }

        bool Includes(long cardId) => includeCard?.Invoke(cardId) ?? true;

        async Task SubtractRowAsync(TableSubtraction table, long cardId, object parameters, bool negative, bool positive)
        {
            if (!guard)
            {
                await executeAsync(table.BatchSql, parameters).ConfigureAwait(false);
                return;
            }

            if (negative)
            {
                throw ArchiveDrift(deckQueueId, cardId, table.Name);
            }

            var changed = await executeAsync(table.GuardedUpdateSql, parameters).ConfigureAwait(false);
            if (changed == 0)
            {
                if (positive)
                {
                    throw ArchiveDrift(deckQueueId, cardId, table.Name);
                }

                return;
            }

            var deleted = await executeAsync(table.DeleteSql, parameters).ConfigureAwait(false);
            onCounts?.Invoke(table.Name, changed, deleted);
        }
    }

    private static InvalidOperationException ArchiveDrift(long deckQueueId, long cardId, string table) =>
        new($"Archive aggregate drift in {table} for deck_queue_id {deckQueueId}, card_id {cardId}.");

    private sealed class TableSubtraction
    {
        internal TableSubtraction(string table, string key, string subtraction, string sufficient, string exhausted)
        {
            Name = table;
            var update = $"UPDATE {table} SET {subtraction} WHERE {key}";
            DeleteSql = $"DELETE FROM {table} WHERE {key} AND {exhausted};";
            GuardedUpdateSql = $"{update} AND {sufficient};";
            BatchSql = $"{update}; {DeleteSql}";
        }

        internal string Name { get; }
        internal string DeleteSql { get; }
        internal string GuardedUpdateSql { get; }
        internal string BatchSql { get; }
    }
}
