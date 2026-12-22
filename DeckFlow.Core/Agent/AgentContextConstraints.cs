namespace DeckFlow.Core.Agent;

/// <summary>Sealed deck constraints with catalog names.</summary>
/// <param name="LockedCards">Cards locked by quantity and zone.</param>
/// <param name="ProhibitedCards">Cards prohibited by the seal.</param>
/// <param name="RequiredPackages">Required packages in sealed order.</param>
/// <param name="LegalQuantityExceptions">Sealed quantity exceptions.</param>
/// <param name="GameChangerCap">Sealed Game Changer cap, if set.</param>
/// <param name="RemovableRequiredIntentCards">Required-intent cards approved for removal.</param>
public sealed record AgentContextConstraints(
    IReadOnlyList<AgentContextCardQuantity> LockedCards,
    IReadOnlyList<AgentContextCard> ProhibitedCards,
    IReadOnlyList<AgentContextPackage> RequiredPackages,
    IReadOnlyList<AgentContextCardQuantity> LegalQuantityExceptions,
    int? GameChangerCap,
    IReadOnlyList<AgentContextCard> RemovableRequiredIntentCards);
