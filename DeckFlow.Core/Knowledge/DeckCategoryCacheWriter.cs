using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DeckFlow.Core.Models;
using DeckFlow.Core.Normalization;
using DeckFlow.Core.Reporting;

namespace DeckFlow.Core.Knowledge;

/// <summary>Writes normalized deck entries and canonical hashes into the category knowledge cache.</summary>
internal static class DeckCategoryCacheWriter
{
    /// <summary>
    /// Replaces the cached category rows for a single deck source.
    /// </summary>
    /// <param name="repository">Repository the categories should be persisted to.</param>
    /// <param name="source">Source label for the deck.</param>
    /// <param name="entries">Deck entries to write.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static async Task ReplaceDeckEntriesAsync(CategoryKnowledgeRepository repository, string source, IEnumerable<DeckEntry> entries, CancellationToken cancellationToken = default)
        => await ReplaceDeckEntriesAsync(repository, source, entries, contentHashWrite: null, cancellationToken);

    /// <summary>
    /// Replaces the cached category rows for a single deck source and optionally writes its hash atomically.
    /// </summary>
    public static async Task ReplaceDeckEntriesAsync(CategoryKnowledgeRepository repository, string source, IEnumerable<DeckEntry> entries, DeckContentHashWrite? contentHashWrite, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentException.ThrowIfNullOrEmpty(source);
        var batch = BuildCanonicalBatch(entries);
        await repository.ReplaceDeckCategoryBatchAsync(source, batch.Observations, batch.Totals, contentHashWrite, cancellationToken);
    }

    // Why: tests exercise the additive writer directly. Queue-linked production writes use ReplaceDeckEntriesAsync with a hash and retention fingerprint.
    /// <summary>
    /// Persists the categories found in a single deck to the repository.
    /// </summary>
    /// <param name="repository">Repository the categories should be persisted to.</param>
    /// <param name="source">Source label for the deck.</param>
    /// <param name="entries">Stack of deck entries to write.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    internal static async Task PersistDeckEntriesAsync(CategoryKnowledgeRepository repository, string source, IEnumerable<DeckEntry> entries, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentException.ThrowIfNullOrEmpty(source);
        if (entries is null)
        {
            return;
        }

        var batch = BuildCanonicalBatch(entries);

        await repository.PersistDeckCategoryBatchAsync(source, batch.Observations, batch.Totals, cancellationToken);
    }

    internal static (IReadOnlyList<(string CardName, string Category, string Board, int Quantity, int DeckCountIncrement)> Observations, IReadOnlyList<(string CardName, string Board)> Totals) BuildCanonicalBatch(IEnumerable<DeckEntry>? entries, bool useLegacyLabels = false, bool includeNonDeckCards = false)
    {
        var counts = new Dictionary<(string CardName, string Category, string Board), (string Category, int Quantity)>(BoardCategoryComparer.Instance);
        var cardBoardHits = new HashSet<(string CardName, string Board)>(CardBoardComparer.Instance);

        if (entries is not null)
        {
            foreach (var entry in entries)
            {
                // Why: category facts exclude non-deck cards, while stored retention fingerprints still count them.
                if (!includeNonDeckCards && entry.IsNonDeckCard)
                {
                    continue;
                }

                var board = NormalizeBoard(entry.Board);
                cardBoardHits.Add((entry.Name, board));
                var labels = useLegacyLabels
                    ? CategoryKnowledgeReporter.SplitCategories(entry.Category)
                    : DeckCategoryLabels.GetDistinctLabels(entry);
                foreach (var category in labels)
                {
                    var key = (entry.Name, category, board);
                    if (counts.TryGetValue(key, out var existing))
                    {
                        // Why: canonical observations keep the ordinal-minimum spelling across the entire group.
                        var spelling = !useLegacyLabels && StringComparer.Ordinal.Compare(category, existing.Category) < 0
                            ? category
                            : existing.Category;
                        counts[key] = (spelling, existing.Quantity + entry.Quantity);
                    }
                    else
                    {
                        counts.Add(key, (category, entry.Quantity));
                    }
                }
            }
        }

        var observations = new List<(string CardName, string Category, string Board, int Quantity, int DeckCountIncrement)>(counts.Count);
        foreach (var group in counts)
        {
            observations.Add((
                group.Key.CardName,
                group.Value.Category,
                group.Key.Board,
                group.Value.Quantity,
                DeckCountIncrement: 1));
        }

        var totals = new List<(string CardName, string Board)>(cardBoardHits.Count);
        foreach (var cardBoard in cardBoardHits)
        {
            totals.Add(cardBoard);
        }

        return (observations, totals);
    }

    internal static string ComputeCanonicalHash(IEnumerable<DeckEntry>? entries)
    {
        var batch = BuildCanonicalBatch(entries);
        var records = new List<string>(batch.Observations.Count + batch.Totals.Count);

        foreach (var observation in batch.Observations)
        {
            records.Add(EncodeRecord(
                "obs",
                CardNormalizer.Normalize(observation.CardName),
                observation.Category,
                observation.Board,
                observation.Quantity.ToString(CultureInfo.InvariantCulture)));
        }

        foreach (var total in batch.Totals)
        {
            records.Add(EncodeRecord(
                "total",
                CardNormalizer.Normalize(total.CardName),
                total.Board));
        }

        records.Sort(StringComparer.Ordinal);
        var canonical = string.Join('\n', records);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    // Why: RET-04 and D-RE retain only category-free commander and mainboard deck identity.
    internal static string ComputeCoreFingerprint(IEnumerable<DeckEntry>? entries)
    {
        // Why: retention hashes already stored in the queue use the legacy split and summing rules.
        var batch = BuildCanonicalBatch(entries, useLegacyLabels: true, includeNonDeckCards: true);
        return ComputeCoreFingerprint(
            batch.Observations.Select(row => (row.CardName, row.Category, row.Board, row.Quantity)),
            batch.Totals);
    }

    // Why: RET-04 and D-RE compare stored row identity without category labels or non-core boards.
    internal static string ComputeCoreFingerprint(
        IEnumerable<(string CardName, string Category, string Board, int Quantity)> observations,
        IEnumerable<(string CardName, string Board)> totals)
    {
        var quantities = observations
            .Where(row => NormalizeBoard(row.Board) is "commander" or "mainboard")
            .GroupBy(row => (Card: CardNormalizer.Normalize(row.CardName), Board: NormalizeBoard(row.Board), Category: row.Category.Trim().ToLowerInvariant()))
            .Select(group => (group.Key.Card, group.Key.Board, Quantity: group.Sum(row => row.Quantity)))
            .GroupBy(row => (row.Card, row.Board))
            .ToDictionary(group => group.Key, group => group.Max(row => row.Quantity));
        var keys = totals
            .Where(row => NormalizeBoard(row.Board) is "commander" or "mainboard")
            .Select(row => (Card: CardNormalizer.Normalize(row.CardName), Board: NormalizeBoard(row.Board)))
            .Concat(quantities.Keys)
            .Distinct();
        var records = keys
            .Select(key => EncodeRecord("core", key.Card, key.Board, (quantities.TryGetValue(key, out var quantity) ? quantity : 0).ToString(CultureInfo.InvariantCulture)))
            .OrderBy(record => record, StringComparer.Ordinal);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', records)));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string EncodeRecord(params string[] fields)
    {
        var builder = new StringBuilder();
        foreach (var field in fields)
        {
            builder.Append(Encoding.UTF8.GetByteCount(field));
            builder.Append(':');
            builder.Append(field);
        }

        return builder.ToString();
    }

    private static string NormalizeBoard(string? board)
    {
        if (string.IsNullOrWhiteSpace(board))
        {
            return "mainboard";
        }

        return board.Trim().ToLowerInvariant();
    }
}
