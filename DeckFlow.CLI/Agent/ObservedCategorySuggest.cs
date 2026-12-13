using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

/// <summary>Category suggestions for the current stored commander.</summary>
/// <param name="CardName">Canonical card name.</param>
/// <param name="ExactCategories">Categories from exact matches.</param>
/// <param name="InferredCategories">Categories inferred from authorized knowledge.</param>
/// <param name="CategoryDeckCounts">Deck counts for category names.</param>
/// <param name="TotalDeckCount">Number of decks containing the card.</param>
/// <param name="NothingFound">Whether the lookup found categories.</param>
public sealed record ObservedCategorySuggest(
    string CardName,
    IReadOnlyList<AgentUntrustedText> ExactCategories,
    IReadOnlyList<AgentUntrustedText> InferredCategories,
    IReadOnlyList<ObservedCategoryCount> CategoryDeckCounts,
    int TotalDeckCount,
    bool NothingFound);
