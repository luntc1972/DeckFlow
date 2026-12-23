namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Describes a card and its quantity in a deck zone.</summary>
public sealed record AgentRunDeckEntry
{
    /// <summary>Gets the canonical card ID.</summary>
    public required Guid CardId { get; init; }

    /// <summary>Gets the card name when present in the stored catalog.</summary>
    public string? Name { get; init; }

    /// <summary>Gets the count in this zone.</summary>
    public int Quantity { get; init; }

    /// <summary>Gets the deck zone.</summary>
    public AgentZone Zone { get; init; }

    /// <summary>Gets the stored card type line.</summary>
    public string? TypeLine { get; init; }

    /// <summary>Gets the stored mana cost, which may be empty.</summary>
    public string? ManaCost { get; init; }

    /// <summary>Gets the stored role labels.</summary>
    public IReadOnlyList<string>? Roles { get; init; }

    /// <summary>Gets the stored category labels.</summary>
    public IReadOnlyList<string>? Categories { get; init; }
}
