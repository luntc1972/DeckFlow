namespace DeckFlow.Core.Manabase;

/// <summary>The condition that determines whether a one-shot mana spell can generate burst mana.</summary>
public enum OneShotManaCondition
{
    /// <summary>A fixed amount with no modeled additional condition.</summary>
    None,

    /// <summary>Requires sacrificing a creature in addition to paying the mana cost.</summary>
    SacrificeCreature,

    /// <summary>Produces one mana for each creature card in the graveyard.</summary>
    CreatureCardsInGraveyard,

    /// <summary>Produces one mana for each land sacrificed to help cast a finisher.</summary>
    SacrificeLands,
}
