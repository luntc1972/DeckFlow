namespace DeckFlow.Core.Agent;

/// <summary>
/// Canonical card identity and exact quantity in a deck zone.
/// </summary>
public sealed record AgentCardQuantity
{
    /// <summary>Canonical Scryfall card ID.</summary>
    public Guid CardId { get; init; }

    /// <summary>Number of copies.</summary>
    public int Quantity { get; init; }

    /// <summary>Committed zone.</summary>
    public AgentZone Zone { get; init; }
}
