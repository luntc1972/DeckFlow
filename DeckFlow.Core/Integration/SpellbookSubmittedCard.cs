namespace DeckFlow.Core.Integration;

/// <summary>A card and its deck-entry mapping in the Spellbook request.</summary>
public sealed record SpellbookSubmittedCard
{
    /// <summary>The name sent to Spellbook.</summary>
    public required string Name { get; init; }

    /// <summary>The request zone, either commanders or main.</summary>
    public required string Zone { get; init; }

    /// <summary>The total quantity sent under this name and zone.</summary>
    public required int Quantity { get; init; }

    /// <summary>The original deck entry names represented by this card.</summary>
    public required IReadOnlyList<string> EntryNames { get; init; }
}
