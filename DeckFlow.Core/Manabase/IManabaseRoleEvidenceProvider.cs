using DeckFlow.Core.Models;

namespace DeckFlow.Core.Manabase;

/// <summary>
/// Supplies the evidence that plan-role tagging classifies from: combo membership and crowd
/// categories. Implementations own transport and persistence; this contract exposes only Core and
/// standard types and does not swallow failures, so the caller decides how to fail open.
/// </summary>
public interface IManabaseRoleEvidenceProvider
{
    /// <summary>True when a combo provider is available; combo lookup is skipped entirely when false.</summary>
    bool HasComboProvider { get; }

    /// <summary>
    /// Returns the card names of each combo fully included in the deck. One combo lookup per call.
    /// </summary>
    /// <param name="deckCards">Deck entries to look up.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Card names per included combo; empty when the lookup yields nothing.</returns>
    Task<IReadOnlyList<IReadOnlyList<string>>> GetIncludedComboCardNamesAsync(
        IReadOnlyList<DeckEntry> deckCards,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns normalized category names for the requested cards in one batch.
    /// </summary>
    /// <param name="cardNames">Card names to look up.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Categories keyed by card name; cards without categories may be absent.</returns>
    Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetCategoriesForNamesAsync(
        IReadOnlyCollection<string> cardNames,
        CancellationToken cancellationToken = default);
}
