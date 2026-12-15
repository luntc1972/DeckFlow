using System.Globalization;

namespace DeckFlow.Core.Knowledge;

internal static class ArchiveManifestSubtraction
{
    internal const string DeckTotalsArchive = "card_deck_totals_archive";
    internal const string CategoryArchive = "card_category_archive";
    internal const string CategoryDeckArchive = "card_category_deck_archive";

    private const int ObservationAmount = 1;

    private static readonly TableSubtraction Totals = new(DeckTotalsArchive, null, ("deck_count", "@DeckCount"));
    private static readonly TableSubtraction Observations = new(CategoryArchive, "category", ("raw_rows", ObservationAmount.ToString(CultureInfo.InvariantCulture)));
    private static readonly TableSubtraction Contributions = new(CategoryDeckArchive, "canonical_category",
        ("included_deck_count", "@IncludedDeckCount"), ("fallback_deck_count", "@FallbackDeckCount"),
        ("included_label_rows", "@IncludedLabelRows"));

    internal static IReadOnlyList<TableSubtraction> Tables { get; } = [Totals, Observations, Contributions];

    internal static async Task SubtractAsync(
        DeckCategoryArchiveManifest manifest,
        long deckQueueId,
        Func<string, object, Task<int>> executeAsync,
        bool guard,
        Func<long, bool>? includeCard = null,
        Action? afterTotals = null,
        Action<string, int, int>? onCounts = null)
    {
        foreach (var row in ReadRows(manifest, includeCard, afterTotals))
        {
            var table = row.Table;
            var parameters = row.CreateParameters();
            if (!guard)
            {
                await executeAsync(table.BatchSql, parameters).ConfigureAwait(false);
                continue;
            }

            if (row.Amounts.IsNegative)
            {
                throw ArchiveDrift(deckQueueId, row.Key.CardId, table.Name);
            }

            var changed = await executeAsync(table.GuardedUpdateSql, parameters).ConfigureAwait(false);
            if (changed == 0)
            {
                if (row.Amounts.IsPositive)
                {
                    throw ArchiveDrift(deckQueueId, row.Key.CardId, table.Name);
                }

                continue;
            }

            var deleted = await executeAsync(table.DeleteSql, parameters).ConfigureAwait(false);
            onCounts?.Invoke(table.Name, changed, deleted);
        }
    }

    /// <summary>Enumerates subtraction rows in the archive writer's lock order.</summary>
    internal static IEnumerable<SubtractionRow> ReadRows(
        DeckCategoryArchiveManifest manifest, Func<long, bool>? includeCard, Action? afterTotals = null)
    {
        foreach (var row in manifest.Totals.Where(row => Includes(row.CardId))
            .OrderBy(row => row.CardId).ThenBy(row => row.Board, StringComparer.Ordinal))
        {
            yield return new SubtractionRow(Totals, new ArchiveKey(row.CardId, "", row.Board), new ArchiveAmounts(row.DeckCount));
        }

        afterTotals?.Invoke();

        foreach (var row in manifest.Observations.Where(row => Includes(row.CardId))
            .OrderBy(row => row.CardId).ThenBy(row => row.Category, StringComparer.Ordinal).ThenBy(row => row.Board, StringComparer.Ordinal))
        {
            yield return new SubtractionRow(Observations, new ArchiveKey(row.CardId, row.Category, row.Board), new ArchiveAmounts(ObservationAmount));
        }

        foreach (var row in manifest.Contributions.Where(row => Includes(row.CardId))
            .OrderBy(row => row.CardId).ThenBy(row => row.CanonicalCategory, StringComparer.Ordinal).ThenBy(row => row.Board, StringComparer.Ordinal))
        {
            yield return new SubtractionRow(Contributions, new ArchiveKey(row.CardId, row.CanonicalCategory, row.Board),
                new ArchiveAmounts(row.IncludedDeckCount, row.FallbackDeckCount, row.IncludedLabelRows));
        }

        bool Includes(long cardId) => includeCard?.Invoke(cardId) ?? true;
    }

    internal static InvalidOperationException ArchiveDrift(long deckQueueId, long cardId, string table) =>
        new($"Archive aggregate drift in {table} for deck_queue_id {deckQueueId}, card_id {cardId}.");

    internal readonly record struct ArchiveKey(long CardId, string Category, string Board);

    internal readonly record struct ArchiveAmounts(long Primary, long Fallback = 0, long IncludedLabelRows = 0)
    {
        internal bool IsNegative => Primary < 0 || Fallback < 0 || IncludedLabelRows < 0;
        internal bool IsPositive => Primary > 0 || Fallback > 0 || IncludedLabelRows > 0;

        internal ArchiveAmounts Subtract(ArchiveAmounts amount) =>
            new(Primary - amount.Primary, Fallback - amount.Fallback, IncludedLabelRows - amount.IncludedLabelRows);
    }

    internal readonly record struct SubtractionRow(TableSubtraction Table, ArchiveKey Key, ArchiveAmounts Amounts)
    {
        internal object CreateParameters() => Table.Name switch
        {
            DeckTotalsArchive => new { Key.CardId, Key.Board, DeckCount = checked((int)Amounts.Primary) },
            CategoryArchive => new { Key.CardId, Key.Category, Key.Board },
            _ => new
            {
                Key.CardId,
                CanonicalCategory = Key.Category,
                Key.Board,
                IncludedDeckCount = checked((int)Amounts.Primary),
                FallbackDeckCount = checked((int)Amounts.Fallback),
                IncludedLabelRows = checked((int)Amounts.IncludedLabelRows),
            },
        };
    }

    // Why: The counters included in the SQL guard and exhaustion test also define the in-memory comparisons.
    internal sealed class TableSubtraction
    {
        private readonly string? _categoryColumn;
        private readonly (string Column, string Amount)[] _counters;

        internal TableSubtraction(string table, string? categoryColumn, params (string Column, string Amount)[] counters)
        {
            Name = table;
            _categoryColumn = categoryColumn;
            _counters = counters;
            var categoryKey = categoryColumn is null ? "" :
                $" AND {categoryColumn} = @{(table == CategoryArchive ? "Category" : "CanonicalCategory")}";
            var key = $"card_id = @CardId{categoryKey} AND board = @Board";
            var subtraction = string.Join(", ", counters.Select(counter => $"{counter.Column} = {counter.Column} - {counter.Amount}"));
            var sufficient = string.Join(" AND ", counters.Select(counter => $"{counter.Column} >= {counter.Amount}"));
            var exhausted = string.Join(" AND ", counters.Select(counter => $"{counter.Column} <= 0"));
            var update = $"UPDATE {table} SET {subtraction} WHERE {key}";
            DeleteSql = $"DELETE FROM {table} WHERE {key} AND {exhausted};";
            GuardedUpdateSql = $"{update} AND {sufficient};";
            BatchSql = $"{update}; {DeleteSql}";
        }

        internal string Name { get; }
        internal string DeleteSql { get; }
        internal string GuardedUpdateSql { get; }
        internal string BatchSql { get; }

        internal bool IsSufficient(ArchiveAmounts current, ArchiveAmounts amount) =>
            current.Primary >= amount.Primary
            && (_counters.Length < 2 || current.Fallback >= amount.Fallback)
            && (_counters.Length < 3 || current.IncludedLabelRows >= amount.IncludedLabelRows);

        internal bool IsExhausted(ArchiveAmounts remaining) =>
            remaining.Primary <= 0
            && (_counters.Length < 2 || remaining.Fallback <= 0)
            && (_counters.Length < 3 || remaining.IncludedLabelRows <= 0);

        internal string SelectForSimulation(bool isPostgres)
        {
            var category = _categoryColumn ?? "''";
            var fallback = _counters.Length < 2 ? "0" : _counters[1].Column;
            var includedLabelRows = _counters.Length < 3 ? "0" : _counters[2].Column;
            var membership = isPostgres ? "= ANY(@ids)" : "IN @ids";
            var locking = isPostgres ? " FOR UPDATE" : "";
            return $"""
                SELECT {Project("card_id", "CardId")}, {category} AS Category, board AS Board,
                    {Project(_counters[0].Column, "PrimaryCount")}, {Project(fallback, "FallbackCount")},
                    {Project(includedLabelRows, "IncludedLabelRows")}
                FROM {Name} WHERE card_id {membership}
                ORDER BY card_id, {(_categoryColumn is null ? "" : _categoryColumn + ", ")}board{locking};
                """;

            string Project(string column, string alias) => CardCategoryRepository.IntegerProjection(column, alias, isPostgres);
        }
    }
}
