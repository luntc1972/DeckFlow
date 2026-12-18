namespace DeckFlow.Core.Content;

/// <summary>Records the reviewed set of items to re-distill.</summary>
/// <param name="FormatVersion">The report schema version.</param>
/// <param name="GeneratedUtc">When the report was generated in UTC.</param>
/// <param name="Items">The selected items, in apply order.</param>
/// <param name="BracketTagCounts">The number of selected items carrying each bracket tag.</param>
/// <param name="TotalProjectedCostUsd">The sum of the projected costs in US dollars.</param>
/// <param name="PublishedFileGapCount">The number of legacy-tagged files outside the selection, or null if not measured.</param>
public sealed record LegacyBracketRetagPreviewReport(
    int FormatVersion,
    DateTimeOffset GeneratedUtc,
    IReadOnlyList<LegacyBracketRetagPreviewItem> Items,
    IReadOnlyDictionary<string, int> BracketTagCounts,
    decimal TotalProjectedCostUsd,
    int? PublishedFileGapCount);
