namespace DeckFlow.Core.Analysis.Primer;

/// <summary>
/// Result of a pure deck-staleness evaluation: whether the current deck drifted from the deck a
/// primer was generated against, the optional changed-card count (null when suppressed), and the
/// current deck's multiset hash (null when no current deck was available).
/// </summary>
/// <param name="IsStale">True when the current deck differs from the generated primer's deck.</param>
/// <param name="ChangedCardCount">Add + remove + quantity-change count (printing swaps excluded), or
/// null when there is no saved generation snapshot to diff against.</param>
/// <param name="CurrentDeckHash">Deck-only multiset hash of the current deck, or null when absent.</param>
public sealed record PrimerStaleness(bool IsStale, int? ChangedCardCount, string? CurrentDeckHash);
