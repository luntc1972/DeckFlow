namespace DeckFlow.Core.Agent;

/// <summary>
/// Sealed user hard criteria and allowed exceptions.
/// </summary>
public sealed record AgentConstraints
{
    /// <summary>Quantity and zone locks.</summary>
    public IReadOnlyList<AgentCardQuantity> LockedCards { get; init; } = Array.Empty<AgentCardQuantity>();

    /// <summary>Prohibited canonical IDs.</summary>
    public IReadOnlyList<Guid> ProhibitedCards { get; init; } = Array.Empty<Guid>();

    /// <summary>Packages requiring verified preservation.</summary>
    public IReadOnlyList<AgentRequiredPackage> RequiredPackages { get; init; } = Array.Empty<AgentRequiredPackage>();

    /// <summary>Explicit requested legal copy exceptions, still subject to rule validation.</summary>
    public IReadOnlyList<AgentCardQuantity> LegalQuantityExceptions { get; init; } = Array.Empty<AgentCardQuantity>();

    /// <summary>Optional cap, subject to verified classification support.</summary>
    public int? GameChangerCap { get; init; }

    /// <summary>User-authorized exceptions to required intent preservation.</summary>
    public IReadOnlyList<Guid> RemovableRequiredIntentCards { get; init; } = Array.Empty<Guid>();
}
