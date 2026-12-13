namespace DeckFlow.Core.Agent;

/// <summary>The exact changes and proposer rationale for one applied revision.</summary>
public sealed record AgentAppliedRevisionOutcome
{
    /// <summary>Gets the applied revision ID.</summary>
    public required Guid RevisionId { get; init; }

    /// <summary>Gets the revision that the changes were applied to.</summary>
    public required Guid BaseRevisionId { get; init; }

    /// <summary>Gets whether this revision is the selected revision or one of its ancestors.</summary>
    public bool IsInSelectedLineage { get; init; }

    /// <summary>Gets the added cards and quantities.</summary>
    public IReadOnlyList<AgentCardQuantity> Adds { get; init; } = [];

    /// <summary>Gets the removed cards, quantities and known combo impacts.</summary>
    public IReadOnlyList<AgentRemovedCardOutcome> Removes { get; init; } = [];

    /// <summary>Gets the bounded untrusted text supplied by the proposer.</summary>
    public AgentUntrustedText? Rationale { get; init; }
}
