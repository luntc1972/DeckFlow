namespace DeckFlow.Core.Agent;

/// <summary>A sealed commander slot.</summary>
/// <param name="CardId">Commander identifier.</param>
/// <param name="Name">Stored catalog name, if available.</param>
/// <param name="Slot">Commander slot number.</param>
public sealed record AgentContextCommander(
    Guid CardId,
    string? Name,
    int Slot)
{
    /// <summary>Gets the labelled owner-supplied name when verification is missing.</summary>
    public AgentUntrustedText? NameText { get; init; }
}
