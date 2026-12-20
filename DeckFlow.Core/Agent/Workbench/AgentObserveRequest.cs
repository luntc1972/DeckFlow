namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Requests an observation on a stored deck revision.</summary>
public sealed record AgentObserveRequest
{
    /// <summary>Gets the target run ID.</summary>
    public required Guid RunId { get; init; }

    /// <summary>Gets the primary revision ID.</summary>
    public required Guid RevisionId { get; init; }

    /// <summary>Gets the observation tool.</summary>
    public required AgentObservationTool Tool { get; init; }

    /// <summary>Gets the case-sensitive scorable Cut Lab role key for discovery.</summary>
    public string? Role { get; init; }

    /// <summary>Gets the stored comparison revision ID for compare or diff.</summary>
    public Guid? AgainstRevisionId { get; init; }

    /// <summary>Validates required IDs and tool-specific argument presence.</summary>
    /// <remarks>The adapter validates the case-sensitive role against scorable Cut Lab role keys.</remarks>
    public string? Validate()
    {
        if (RunId == Guid.Empty || RevisionId == Guid.Empty)
        {
            return "Run and revision IDs must be nonempty.";
        }

        if (!Enum.IsDefined(Tool))
        {
            return "Observation tool is unsupported.";
        }

        if (Tool == AgentObservationTool.Discover ? string.IsNullOrWhiteSpace(Role) : Role is not null)
        {
            return "A role is required for discover and is only allowed for discover.";
        }

        var isComparison = Tool is AgentObservationTool.Compare or AgentObservationTool.Diff;
        if (isComparison ? AgainstRevisionId is null || AgainstRevisionId == Guid.Empty : AgainstRevisionId is not null)
        {
            return "A nonempty comparison revision ID is required for compare and diff and is only allowed for those tools.";
        }

        return null;
    }
}
