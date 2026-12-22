namespace DeckFlow.Core.Agent;

/// <summary>A sealed required card package.</summary>
/// <param name="Id">Sealed package identifier.</param>
/// <param name="Cards">Required cards and quantities by zone.</param>
/// <param name="Conditions">Required conditions from the run spec.</param>
/// <param name="RequiresSpellbookEvidence">Whether the package requires Spellbook evidence.</param>
public sealed record AgentContextPackage(
    string Id,
    IReadOnlyList<AgentContextCardQuantity> Cards,
    IReadOnlyList<string> Conditions,
    bool RequiresSpellbookEvidence);
