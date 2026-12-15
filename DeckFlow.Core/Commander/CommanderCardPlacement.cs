namespace DeckFlow.Core.Commander;

/// <summary>A card's placement in a Commander deck.</summary>
public enum CommanderCardPlacement
{
    /// <summary>The card is in the main deck.</summary>
    MainDeck,

    /// <summary>The card is in the command zone.</summary>
    CommandZone,

    /// <summary>The card is the companion.</summary>
    Companion,
}
