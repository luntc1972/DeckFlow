namespace DeckFlow.Core.Knowledge;

/// <summary>
/// Represents a card in a commander deck.
/// </summary>
/// <param name="DeckId">Deck queue identifier.</param>
/// <param name="CardName">Name of the observed card.</param>
/// <param name="Board">Board containing the card.</param>
public sealed record CommanderDeckCard(long DeckId, string CardName, string Board);
