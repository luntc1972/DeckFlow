namespace DeckFlow.Core.Agent;

/// <summary>A sealed required card package.</summary>
/// <param name="Id">Bounded, untrusted package identifier.</param>
/// <param name="Cards">Required cards and quantities by zone.</param>
/// <param name="Conditions">Bounded, untrusted conditions in sealed order.</param>
/// <param name="RequiresSpellbookEvidence">Whether the package requires Spellbook evidence.</param>
public sealed record AgentContextPackage(
    AgentUntrustedText? Id,
    IReadOnlyList<AgentContextCardQuantity> Cards,
    IReadOnlyList<AgentUntrustedText?> Conditions,
    bool RequiresSpellbookEvidence);
