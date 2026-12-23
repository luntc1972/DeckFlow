namespace DeckFlow.Core.Agent;

/// <summary>A card reference with an exact quantity and zone.</summary>
/// <param name="CardId">Card identifier.</param>
/// <param name="Name">Stored catalog name, if available.</param>
/// <param name="Quantity">Sealed quantity.</param>
/// <param name="Zone">Sealed zone.</param>
public sealed record AgentContextCardQuantity(
    Guid CardId,
    string? Name,
    int Quantity,
    AgentZone Zone)
{
    /// <summary>Gets the labelled owner-supplied name when verification is missing.</summary>
    public AgentUntrustedText? NameText { get; init; }
}
