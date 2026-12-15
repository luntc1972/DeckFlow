using System.Globalization;

namespace DeckFlow.Core.Knowledge;

internal static class ArchiveManifestSubtraction
{
    internal const string DeckTotalsArchive = "card_deck_totals_archive";
    internal const string CategoryArchive = "card_category_archive";
    internal const string CategoryDeckArchive = "card_category_deck_archive";

    private const int ObservationAmount = 1;

    private static readonly TableSubtraction Totals = new(DeckTotalsArchive, null, null, ("deck_count", "@DeckCount"));
    private static readonly TableSubtraction Observations = new(CategoryArchive, "category", "Category", ("raw_rows", ObservationAmount.ToString(CultureInfo.InvariantCulture)));
    private static readonly TableSubtraction Contributions = new(CategoryDeckArchive, "canonical_category", "CanonicalCategory",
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
            var parameters = row.Parameters;
            if (!guard)
            {
                await executeAsync(table.BatchSql, parameters).ConfigureAwait(false);
                continue;
            }

            // Why: Tests use guarded SQL as a parity oracle for the archive simulation.
            row.ThrowIfDrift(deckQueueId);
            var changed = await executeAsync(table.GuardedUpdateSql, parameters).ConfigureAwait(false);
            if (changed == 0)
            {
                row.ThrowIfDrift(deckQueueId, missingOrInsufficient: true);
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
            yield return new SubtractionRow(Totals, new ArchiveKey(row.CardId, "", row.Board), new ArchiveAmounts(row.DeckCount),
                new { row.CardId, row.Board, row.DeckCount });
        }

        afterTotals?.Invoke();

        foreach (var row in manifest.Observations.Where(row => Includes(row.CardId))
            .OrderBy(row => row.CardId).ThenBy(row => row.Category, StringComparer.Ordinal).ThenBy(row => row.Board, StringComparer.Ordinal))
        {
            yield return new SubtractionRow(Observations, new ArchiveKey(row.CardId, row.Category, row.Board), new ArchiveAmounts(ObservationAmount),
                new { row.CardId, row.Category, row.Board });
        }

        foreach (var row in manifest.Contributions.Where(row => Includes(row.CardId))
            .OrderBy(row => row.CardId).ThenBy(row => row.CanonicalCategory, StringComparer.Ordinal).ThenBy(row => row.Board, StringComparer.Ordinal))
        {
            yield return new SubtractionRow(Contributions, new ArchiveKey(row.CardId, row.CanonicalCategory, row.Board),
                new ArchiveAmounts(row.IncludedDeckCount, row.FallbackDeckCount, row.IncludedLabelRows),
                new { row.CardId, row.CanonicalCategory, row.Board, row.IncludedDeckCount, row.FallbackDeckCount, row.IncludedLabelRows });
        }

        bool Includes(long cardId) => includeCard?.Invoke(cardId) ?? true;
    }

    internal readonly record struct ArchiveKey(long CardId, string Category, string Board);

    internal readonly record struct ArchiveAmounts(long Primary, long Fallback = 0, long IncludedLabelRows = 0)
    {
        internal bool IsNegative => Primary < 0 || Fallback < 0 || IncludedLabelRows < 0;
        internal bool IsPositive => Primary > 0 || Fallback > 0 || IncludedLabelRows > 0;

        internal bool IsSufficientFor(ArchiveAmounts amount) =>
            Primary >= amount.Primary && Fallback >= amount.Fallback && IncludedLabelRows >= amount.IncludedLabelRows;

        internal ArchiveAmounts Subtract(ArchiveAmounts amount) =>
            new(Primary - amount.Primary, Fallback - amount.Fallback, IncludedLabelRows - amount.IncludedLabelRows);
    }

    internal readonly record struct SubtractionRow(TableSubtraction Table, ArchiveKey Key, ArchiveAmounts Amounts, object Parameters)
    {
        internal void ThrowIfDrift(long deckQueueId, bool missingOrInsufficient = false)
        {
            if (Amounts.IsNegative || (missingOrInsufficient && Amounts.IsPositive))
            {
                throw new InvalidOperationException($"Archive aggregate drift in {Table.Name} for deck_queue_id {deckQueueId}, card_id {Key.CardId}.");
            }
        }
    }

    // Why: The same counter definitions drive the SQL guard and the simulation projection.
    internal sealed class TableSubtraction
    {
        private readonly string? _categoryColumn;
        private readonly (string Column, string Amount)[] _counters;

        internal TableSubtraction(string table, string? categoryColumn, string? categoryParameter,
            params (string Column, string Amount)[] counters)
        {
            Name = table;
            _categoryColumn = categoryColumn;
            _counters = counters;
            var categoryKey = categoryColumn is null ? "" :
                $" AND {categoryColumn} = @{categoryParameter}";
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
