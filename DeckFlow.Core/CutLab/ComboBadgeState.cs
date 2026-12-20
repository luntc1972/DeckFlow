namespace DeckFlow.Core.CutLab;

/// <summary>Combo badge state attached to structural finding evidence when combo context applies.</summary>
public enum ComboBadgeState
{
    /// <summary>The card is part of a complete combo in the pool.</summary>
    CompletePiece,

    /// <summary>The card is one piece away from completing a combo line.</summary>
    NeedsPartner,
}
