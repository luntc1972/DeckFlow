using DeckFlow.Core.Agent;

namespace DeckFlow.CLI.Agent;

/// <summary>Describes a card in the current revision returned by the agent status command.</summary>
internal sealed record AgentStatusCard
{
    /// <summary>Gets the canonical card identifier.</summary>
    public required Guid CardId { get; init; }

    /// <summary>Gets the display name from the stored catalog, when available.</summary>
    public string? Name { get; init; }

    /// <summary>Gets the number of copies in this zone.</summary>
    public required int Quantity { get; init; }

    /// <summary>Gets the zone containing the card.</summary>
    public required AgentZone Zone { get; init; }
}
