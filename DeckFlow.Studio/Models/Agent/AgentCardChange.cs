using DeckFlow.Core.Agent;

namespace DeckFlow.Studio.Models.Agent;

/// <summary>One addition to or removal from a revision.</summary>
/// <param name="Name">The card name.</param>
/// <param name="Quantity">The number of copies changed.</param>
/// <param name="Zone">The affected zone.</param>
public sealed record AgentCardChange(
    string Name,
    int Quantity,
    AgentZone Zone);
