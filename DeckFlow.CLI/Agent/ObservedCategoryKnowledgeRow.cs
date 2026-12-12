using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

/// <summary>Card-level commander category knowledge admitted to the session.</summary>
/// <param name="Category">Untrusted source category.</param>
/// <param name="CardName">Observed card name.</param>
/// <param name="Count">Number of category occurrences for the card.</param>
/// <param name="DeckCount">Number of represented decks.</param>
public sealed record ObservedCategoryKnowledgeRow(AgentUntrustedText Category, string CardName, int Count, int DeckCount);
