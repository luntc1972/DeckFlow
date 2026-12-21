namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Requests restoration of a stored ancestor.</summary>
public sealed record AgentRollbackRequest
{
    /// <summary>Gets the target run ID.</summary>
    public required Guid RunId { get; init; }

    /// <summary>Gets the revision expected to be current.</summary>
    public required Guid ExpectedCurrentRevisionId { get; init; }

    /// <summary>Gets the ancestor to restore.</summary>
    public required Guid TargetRevisionId { get; init; }

    /// <summary>Gets the optional owner authorization.</summary>
    public AgentRollbackAuthorization? Authorization { get; init; }

    /// <summary>Validates required IDs and owner-only authorization.</summary>
    public string? Validate(AgentWorkbenchCaller caller)
    {
        if (RunId == Guid.Empty || ExpectedCurrentRevisionId == Guid.Empty || TargetRevisionId == Guid.Empty)
        {
            return "Run and revision IDs must be nonempty.";
        }

        if (Authorization is null)
        {
            return null;
        }

        if (caller != AgentWorkbenchCaller.Owner)
        {
            return "Rollback authorization requires the owner caller.";
        }

        return Authorization.RunId == Guid.Empty || Authorization.TargetRevisionId == Guid.Empty
            ? "Authorization run and revision IDs must be nonempty."
            : null;
    }
}
