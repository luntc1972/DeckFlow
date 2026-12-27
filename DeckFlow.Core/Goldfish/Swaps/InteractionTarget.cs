namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Objects a card can answer.</summary>
[Flags]
public enum InteractionTarget
{
    /// <summary>No answer target.</summary>
    None = 0,
    /// <summary>Creatures.</summary>
    Creature = 1,
    /// <summary>Artifacts.</summary>
    Artifact = 2,
    /// <summary>Enchantments.</summary>
    Enchantment = 4,
    /// <summary>Planeswalkers.</summary>
    Planeswalker = 8,
    /// <summary>Lands.</summary>
    Land = 16,
    /// <summary>Spells on the stack.</summary>
    Spell = 32
}
