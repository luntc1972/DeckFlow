using DeckFlow.Core.Goldfish;

namespace DeckFlow.Web.Services.Goldfish;

/// <summary>Prepares decks for goldfish swap tests.</summary>
public interface IGoldfishSwapService
{
    /// <summary>Resolves the deck and candidates, then profiles each deck with its own combos.</summary>
    /// <param name="request">Deck, alternate swap sets, and cards to keep.</param>
    /// <param name="cancellationToken">Cancellation token for deck, card, and combo lookups.</param>
    /// <returns>The prepared current deck and variants.</returns>
    Task<PreparedSwapTest> PrepareAsync(SwapRequest request, CancellationToken cancellationToken = default,
        GoldfishCardRules? cardRules = null);
}
