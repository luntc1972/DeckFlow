namespace DeckFlow.Core.Manabase;

/// <summary>
/// The outcome of the cheap "Load deck" step: the deck resolved and classified, with its detected
/// cost suggestions, but no simulation/report. Feeds the review-and-edit-then-analyze flow.
/// </summary>
/// <param name="InputSummary">Short human summary (card/land counts) of what was loaded.</param>
/// <param name="Unresolved">Card names Scryfall could not resolve (excluded from the math).</param>
/// <param name="ImportWarning">Optional notice from the deck importer (e.g. a fallback path).</param>
/// <param name="Suggestions">Auto-detected alt/reduced-cost suggestions to pre-populate the override box.</param>
public sealed record ManabaseLoadResult(
    string InputSummary,
    IReadOnlyList<string> Unresolved,
    string? ImportWarning,
    IReadOnlyList<CostSuggestion> Suggestions);
