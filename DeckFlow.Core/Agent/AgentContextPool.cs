namespace DeckFlow.Core.Agent;

/// <summary>Sealed pool policy and revision-specific main-deck quantities.</summary>
/// <param name="Mode">Sealed pool mode.</param>
/// <param name="RemovalsOnly">Whether the run permits only removals.</param>
/// <param name="ExplicitUserApproval">Whether the user explicitly approved the pool.</param>
/// <param name="AdditionsAllowed">Whether the pool policy and batch limit allow additions.</param>
/// <param name="Entries">Main-deck limits, or null for an unlimited pool.</param>
public sealed record AgentContextPool(
    AgentPoolMode Mode,
    bool RemovalsOnly,
    bool ExplicitUserApproval,
    bool AdditionsAllowed,
    IReadOnlyList<AgentContextPoolEntry>? Entries);
