namespace DeckFlow.Core.Agent;

/// <summary>Raw manabase castability for the eligible cast targets of a deck revision.</summary>
public sealed record AgentCastabilityAssessment
{
    /// <summary>Gets the basis of the reported castability metrics.</summary>
    public AgentCastabilityBasis Basis => AgentCastabilityBasis.Unadjusted;

    /// <summary>Whether intent limits castability for any candidate in this assessment.</summary>
    public bool HasIntentLimitation { get; init; }

    /// <summary>Gets the assessed cast targets and their raw results.</summary>
    public IReadOnlyList<AgentCastabilityTarget> Targets { get; init; } = Array.Empty<AgentCastabilityTarget>();

    /// <summary>Gets candidate card IDs excluded because their cast intent is Never.</summary>
    public IReadOnlyList<Guid> ExcludedNeverCastCardIds { get; init; } = Array.Empty<Guid>();
}
