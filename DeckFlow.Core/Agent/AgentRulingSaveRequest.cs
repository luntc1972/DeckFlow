namespace DeckFlow.Core.Agent;

/// <summary>Supplies the ruling content to record before attempting a save.</summary>
/// <param name="CardId">The card's id.</param>
/// <param name="CardName">The card name used in the run.</param>
/// <param name="Scope">The decks to which the ruling applies.</param>
/// <param name="RolesAdded">The role keys to add.</param>
/// <param name="RolesRemoved">The role keys to remove.</param>
/// <param name="Reason">The supplied reason for the ruling.</param>
public sealed record AgentRulingSaveRequest(
    Guid CardId,
    string CardName,
    AgentRulingSaveScope Scope,
    IReadOnlyList<string> RolesAdded,
    IReadOnlyList<string> RolesRemoved,
    string Reason);
