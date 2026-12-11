namespace DeckFlow.Core.Agent;

/// <summary>
/// Explicit command-zone slot commitment.
/// </summary>
public sealed record AgentCommanderSlot
{
    /// <summary>Canonical Scryfall card ID.</summary>
    public Guid CardId { get; init; }

    /// <summary>One-based command-zone slot number.</summary>
    public int Slot { get; init; }
}
