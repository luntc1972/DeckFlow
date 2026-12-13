using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

/// <summary>Deck-count evidence for a category.</summary>
/// <param name="Category">Untrusted category name.</param>
/// <param name="DeckCount">Number of decks with this category.</param>
public sealed record ObservedCategoryCount(
    AgentUntrustedText Category,
    int DeckCount);
