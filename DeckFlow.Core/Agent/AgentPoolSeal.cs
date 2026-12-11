namespace DeckFlow.Core.Agent;

/// <summary>
/// Authorized candidate source and quantity commitments.
/// </summary>
public sealed record AgentPoolSeal
{
    /// <summary>Authorized candidate source.</summary>
    public AgentPoolMode Mode { get; init; }

    /// <summary>Whether change sets may only remove cards.</summary>
    public bool RemovalsOnly { get; init; }

    /// <summary>Whether the user explicitly approved this pool.</summary>
    public bool ExplicitUserApproval { get; init; }

    /// <summary>Original canonical identity, quantity and zone commitments.</summary>
    public IReadOnlyList<AgentCardQuantity> OriginalEntries { get; init; } = Array.Empty<AgentCardQuantity>();

    /// <summary>Allowed pool quantities for original-only or approved-list mode.</summary>
    public IReadOnlyList<AgentCardQuantity> Entries { get; init; } = Array.Empty<AgentCardQuantity>();
}
