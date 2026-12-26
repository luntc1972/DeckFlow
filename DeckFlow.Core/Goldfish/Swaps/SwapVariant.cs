namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>A candidate deck for comparison with the current deck.</summary>
/// <param name="Id">Unique identifier for the variant.</param>
/// <param name="Deck">Deck to simulate.</param>
public sealed record SwapVariant(string Id, GoldfishDeck Deck);
