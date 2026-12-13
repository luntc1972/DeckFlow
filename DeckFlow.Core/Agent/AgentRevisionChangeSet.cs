namespace DeckFlow.Core.Agent;

/// <summary>A bounded set of canonical card changes against a specific deck revision.</summary>
public sealed record AgentRevisionChangeSet
{
    /// <summary>Gets the exact revision to which the changes apply.</summary>
    public required Guid BaseRevisionId { get; init; }

    /// <summary>Gets the positive quantities to add by card and zone.</summary>
    public IReadOnlyList<AgentCardQuantity> Adds { get; init; } = [];

    /// <summary>Gets the positive quantities to remove by card and zone.</summary>
    public IReadOnlyList<AgentCardQuantity> Removes { get; init; } = [];
}
