namespace DeckFlow.Core.Agent;

/// <summary>A card reference with its stored catalog name.</summary>
/// <param name="CardId">Card identifier.</param>
/// <param name="Name">Stored catalog name, if available.</param>
public sealed record AgentContextCard(
    Guid CardId,
    string? Name)
{
    /// <summary>Gets the labelled owner-supplied name when verification is missing.</summary>
    public AgentUntrustedText? NameText { get; init; }
}
