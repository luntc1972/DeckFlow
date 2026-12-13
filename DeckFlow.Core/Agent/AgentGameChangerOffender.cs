namespace DeckFlow.Core.Agent;

/// <summary>A canonical Game Changer and its full quantity in an over-cap revision.</summary>
public sealed record AgentGameChangerOffender
{
    /// <summary>The canonical card ID.</summary>
    public required Guid CardId { get; init; }

    /// <summary>The quantity of this card across all deck zones.</summary>
    public required long Quantity { get; init; }
}
