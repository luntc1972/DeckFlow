using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

/// <summary>Deck entry context admitted to the session.</summary>
/// <param name="Name">Name matched to a canonical Scryfall identity.</param>
/// <param name="Quantity">Number of copies on the board.</param>
/// <param name="Board">Board containing the entry.</param>
/// <param name="Category">Untrusted source category, if present.</param>
public sealed record ObservedDeckEntry(string Name, int Quantity, string Board, AgentUntrustedText? Category);
