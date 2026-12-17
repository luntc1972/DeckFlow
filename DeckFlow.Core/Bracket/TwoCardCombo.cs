namespace DeckFlow.Core.Bracket;

/// <summary>
/// A two-card combination found in a deck that can produce a winning or game-deciding outcome.
/// The Web layer maps <c>SpellbookCombo</c> to this record for Commander evaluation
/// so <c>DeckFlow.Core</c> can consume combo evidence without depending on <c>DeckFlow.Web</c>.
/// </summary>
/// <param name="CardNames">The names of the two cards forming the combo.</param>
/// <param name="Results">Outcome descriptions (e.g., "Infinite mana", "Win the game").</param>
public sealed record TwoCardCombo(
    IReadOnlyList<string> CardNames,
    IReadOnlyList<string> Results);
