using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

/// <summary>Aggregate commander category knowledge admitted to the session.</summary>
/// <param name="Category">Untrusted source category.</param>
/// <param name="Count">Category occurrence count.</param>
/// <param name="DeckCount">Number of represented decks.</param>
/// <param name="DeckShare">Share of observed decks in the category.</param>
public sealed record ObservedCommanderCategorySummary(AgentUntrustedText Category, int Count, int DeckCount, double DeckShare);
