namespace DeckFlow.Core.Manabase;

/// <summary>One physical library card and its explicitly supplied Manabase traits.</summary>
public sealed record CommanderGoalLibrarySlot(string SlotId, string CardName)
{
    /// <summary>Recurring mana produced by this card. Synthetic grant sources are unsupported.</summary>
    public ManaSource? Source { get; init; }

    /// <summary>Optional fixed spell requirements for keep context, ramp, and named answers. Quantity must be one.</summary>
    public SpellRequirement? Spell { get; init; }

    /// <summary>Optional fixed unconditional one-shot mana from this physical card.</summary>
    public OneShotMana? Ritual { get; init; }

    /// <summary>Chance this physical recurring source is active in a game, independent of its shuffle position.</summary>
    public double ActivationProbability { get; init; } = 1;

    /// <summary>Whether the supplied activation has restrictions that cannot certify an answer hold.</summary>
    public bool UnsupportedHoldActivation { get; init; }
}
