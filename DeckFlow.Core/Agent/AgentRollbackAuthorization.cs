namespace DeckFlow.Core.Agent;

/// <summary>User-written approval to restore a specific ancestor in a specific run.</summary>
public sealed record AgentRollbackAuthorization
{
    /// <summary>Gets the user authority attributed by the input boundary.</summary>
    public required AgentAuthority AuthorizedBy { get; init; }

    /// <summary>Gets the run to which the approval applies.</summary>
    public required Guid RunId { get; init; }

    /// <summary>Gets the exact revision authorized for restoration.</summary>
    public required Guid TargetRevisionId { get; init; }
}
