namespace DeckFlow.Core.Content;

/// <summary>Records the outcomes of applying a legacy bracket preview.</summary>
/// <param name="FormatVersion">The report schema version.</param>
/// <param name="GeneratedUtc">When the report was generated in UTC.</param>
/// <param name="Items">The item outcomes in preview order.</param>
/// <param name="RefusalReason">The reason apply was refused, or null if it ran.</param>
/// <param name="Cancelled">Whether cancellation interrupted apply.</param>
/// <param name="InProgress">Whether this is the placeholder written before processing items.</param>
public sealed record LegacyBracketRetagApplyReport(
    int FormatVersion,
    DateTimeOffset GeneratedUtc,
    IReadOnlyList<RedistillItemResult> Items,
    string? RefusalReason,
    bool Cancelled = false,
    bool InProgress = false);
