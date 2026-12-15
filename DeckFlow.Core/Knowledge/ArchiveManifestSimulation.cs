using System.Data.Common;
using Dapper;
using static DeckFlow.Core.Knowledge.ArchiveManifestSubtraction;

namespace DeckFlow.Core.Knowledge;

/// <summary>Simulates guarded subtraction against archive rows that the purge will delete in bulk.</summary>
internal sealed class ArchiveManifestSimulation
{
    private readonly Dictionary<TableSubtraction, TableState> _tables = new();

    private ArchiveManifestSimulation()
    {
    }

    /// <summary>Loads eligible rows and locks existing PostgreSQL rows until the purge transaction completes.</summary>
    internal static async Task<ArchiveManifestSimulation> ReadAsync(
        DbConnection connection, DbTransaction transaction, long[] ids, bool isPostgres, CancellationToken cancellationToken)
    {
        var simulation = new ArchiveManifestSimulation();
        foreach (var table in Tables)
        {
            var rows = await connection.QueryAsync<StoredArchiveRow>(new CommandDefinition(table.SelectForSimulation(isPostgres),
                new { ids }, transaction, cancellationToken: cancellationToken)).ConfigureAwait(false);
            simulation._tables.Add(table, new TableState(rows.ToDictionary(
                row => new ArchiveKey(row.CardId, row.Category, row.Board),
                row => new ArchiveAmounts(row.PrimaryCount, row.FallbackCount, row.IncludedLabelRows))));
        }
        return simulation;
    }

    /// <summary>Applies one manifest in the same row order and with the same drift checks as guarded SQL subtraction.</summary>
    internal void Subtract(DeckCategoryArchiveManifest manifest, long deckQueueId, Func<long, bool> includeCard)
    {
        foreach (var row in ReadRows(manifest, includeCard))
        {
            var table = row.Table;
            var state = _tables[table];
            var matched = state.Rows.TryGetValue(row.Key, out var current) && current.IsSufficientFor(row.Amounts);
            row.ThrowIfDrift(deckQueueId, missingOrInsufficient: !matched);
            if (!matched)
            {
                continue;
            }

            state.Updated++;
            var remaining = current.Subtract(row.Amounts);
            if (!remaining.IsPositive)
            {
                state.Rows.Remove(row.Key);
                state.Deleted++;
            }
            else
            {
                state.Rows[row.Key] = remaining;
            }
        }
    }

    internal (int Updated, int Deleted) GetCounts(string table)
    {
        var state = GetState(table);
        return (state.Updated, state.Deleted);
    }

    // Why: The guarded SQL parity test compares complete row state as well as counts.
    internal IReadOnlyDictionary<ArchiveKey, ArchiveAmounts> GetRows(string table) => GetState(table).Rows;

    private TableState GetState(string table) => _tables[Tables.Single(candidate => candidate.Name == table)];

    private sealed class TableState(Dictionary<ArchiveKey, ArchiveAmounts> rows)
    {
        internal Dictionary<ArchiveKey, ArchiveAmounts> Rows { get; } = rows;
        internal int Updated { get; set; }
        internal int Deleted { get; set; }
    }

    private sealed class StoredArchiveRow
    {
        public long CardId { get; init; }
        public string Category { get; init; } = string.Empty;
        public string Board { get; init; } = string.Empty;
        public long PrimaryCount { get; init; }
        public long FallbackCount { get; init; }
        public long IncludedLabelRows { get; init; }
    }
}
