namespace DeckFlow.Core.Knowledge;

/// <summary>A canonical role and its frequency among decks that contain a card on one board.</summary>
/// <param name="CanonicalRole">Case-folded canonical category key.</param>
/// <param name="DecksWithRole">Number of decks that assigned the role to the card.</param>
/// <param name="DecksWithCardOnBoard">Number of decks containing the card on the board.</param>
public sealed record BoardCategoryRole(string CanonicalRole, long DecksWithRole, long DecksWithCardOnBoard)
{
    /// <summary>Share of board appearances that assigned this role to the card.</summary>
    public double Share => (double)DecksWithRole / DecksWithCardOnBoard;
}
