namespace DeckFlow.Core.Commander;

/// <summary>Identifies the published category of a Commander Game Changer.</summary>
public enum CommanderGameChangerCategory
{
    /// <summary>Cards that disrupt opponents' plans.</summary>
    Disruption,

    /// <summary>Cards that find specific cards.</summary>
    Tutors,

    /// <summary>Cards that provide resource advantage.</summary>
    ResourceAdvantage,

    /// <summary>Permanents that provide fast mana.</summary>
    PermanentFastMana,

    /// <summary>Cards that enable combos.</summary>
    ComboPieces,
}
