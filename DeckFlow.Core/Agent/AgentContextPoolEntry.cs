namespace DeckFlow.Core.Agent;

/// <summary>A limited main-deck card and its current pool headroom.</summary>
/// <param name="CardId">Card identifier.</param>
/// <param name="Name">Stored catalog name, if available.</param>
/// <param name="MaxQuantity">Sealed maximum main-deck quantity.</param>
/// <param name="CurrentQuantity">Current main-deck quantity.</param>
/// <param name="RemainingAddQuantity">Available capacity under the pool limit.</param>
public sealed record AgentContextPoolEntry(
    Guid CardId,
    string? Name,
    long MaxQuantity,
    long CurrentQuantity,
    long RemainingAddQuantity)
{
    /// <summary>Gets the labelled owner-supplied name when verification is missing.</summary>
    public AgentUntrustedText? NameText { get; init; }
}
