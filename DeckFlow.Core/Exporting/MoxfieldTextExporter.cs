using System.Text;
using DeckFlow.Core.Models;

namespace DeckFlow.Core.Exporting;

/// <summary>
/// Serializes deck entries to Moxfield plain-text import format.
/// </summary>
public static class MoxfieldTextExporter
{
    /// <summary>
    /// Writes deck entries to <paramref name="outputPath"/> using Moxfield plain-text import format.
    /// </summary>
    /// <param name="entries">Deck entries to serialize.</param>
    /// <param name="outputPath">Path to the output file.</param>
    public static void WriteFile(List<DeckEntry> entries, string outputPath)
        => WriteFile(entries, outputPath, includeCommanderSection: false);

    /// <summary>
    /// Writes deck entries to <paramref name="outputPath"/> using Moxfield plain text.
    /// </summary>
    /// <param name="entries">Deck entries to serialize.</param>
    /// <param name="outputPath">Path to the output file.</param>
    /// <param name="includeCommanderSection">Whether to write commanders in a separate section.</param>
    public static void WriteFile(List<DeckEntry> entries, string outputPath, bool includeCommanderSection)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        File.WriteAllText(outputPath, ToText(entries, includeCommanderSection));
    }

    /// <summary>
    /// Converts deck entries to Moxfield plain-text import format.
    /// </summary>
    /// <param name="entries">Deck entries to serialize.</param>
    /// <returns>The serialized Moxfield import text.</returns>
    public static string ToText(List<DeckEntry> entries)
        => ToText(entries, includeCommanderSection: false);

    /// <summary>
    /// Converts deck entries to Moxfield plain-text import format.
    /// </summary>
    /// <param name="entries">Deck entries to serialize.</param>
    /// <param name="includeCommanderSection">Whether to write commanders in a separate section.</param>
    /// <returns>The serialized deck text.</returns>
    public static string ToText(List<DeckEntry> entries, bool includeCommanderSection)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        if (includeCommanderSection)
        {
            AppendSection(builder, "Commander", entries.Where(entry => IsCommanderBoard(entry.Board)).ToList());
        }

        AppendSection(builder, null, entries.Where(entry => string.Equals(entry.Board, "mainboard", StringComparison.OrdinalIgnoreCase)
            || (!includeCommanderSection && IsCommanderBoard(entry.Board))).ToList());
        AppendSection(builder, "Maybeboard", entries.Where(entry => string.Equals(entry.Board, "maybeboard", StringComparison.OrdinalIgnoreCase)).ToList());
        return builder.ToString().TrimEnd();
    }

    private static void AppendSection(StringBuilder builder, string? header, List<DeckEntry> entries)
    {
        if (entries.Count == 0)
        {
            return;
        }

        if (builder.Length > 0)
        {
            builder.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(header))
        {
            builder.AppendLine($"{header}:");
        }

        foreach (var entry in entries.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase))
        {
            builder.AppendLine(FormatLine(entry));
        }
    }

    private static string FormatLine(DeckEntry entry)
    {
        var line = new StringBuilder();
        line.Append($"{entry.Quantity} {entry.Name}");

        if (!string.IsNullOrWhiteSpace(entry.SetCode) && !string.IsNullOrWhiteSpace(entry.CollectorNumber))
        {
            line.Append($" ({entry.SetCode}) {entry.CollectorNumber}");
        }

        if (entry.IsFoil)
        {
            line.Append(" *F*");
        }

        if (!string.IsNullOrWhiteSpace(entry.Category))
        {
            foreach (var tag in entry.Category.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                line.Append($" #{tag}");
            }
        }

        return line.ToString();
    }

    private static bool IsCommanderBoard(string board)
        => string.Equals(board, "commander", StringComparison.OrdinalIgnoreCase);
}
