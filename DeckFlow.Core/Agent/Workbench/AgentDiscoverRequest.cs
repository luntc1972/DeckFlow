namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Requests discovery for a scorable Cut Lab role.</summary>
public sealed record AgentDiscoverRequest
{
    /// <summary>Gets the target run ID.</summary>
    public required Guid RunId { get; init; }

    /// <summary>Gets the primary revision ID.</summary>
    public required Guid RevisionId { get; init; }

    /// <summary>Gets the case-sensitive role key validated by the adapter.</summary>
    public required string Role { get; init; }

    /// <summary>Validates required IDs and role presence.</summary>
    public string? Validate() => new AgentObserveRequest
    {
        RunId = RunId,
        RevisionId = RevisionId,
        Tool = AgentObservationTool.Discover,
        Role = Role
    }.Validate();
}
