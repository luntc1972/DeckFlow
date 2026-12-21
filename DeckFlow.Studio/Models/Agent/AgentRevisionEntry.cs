namespace DeckFlow.Studio.Models.Agent;

/// <summary>One node in the run revision lineage.</summary>
/// <param name="Id">The revision identifier.</param>
/// <param name="Label">The revision label.</param>
/// <param name="ParentId">The parent identifier, if any.</param>
/// <param name="Created">The revision creation timestamp.</param>
public sealed record AgentRevisionEntry(
    string Id,
    string Label,
    string? ParentId,
    DateTimeOffset Created);
