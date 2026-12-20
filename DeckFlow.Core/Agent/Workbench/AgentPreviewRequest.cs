namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Requests evaluation of a revision change set.</summary>
public sealed record AgentPreviewRequest
{
    /// <summary>Gets the target run ID.</summary>
    public required Guid RunId { get; init; }

    /// <summary>Gets the base revision, adds, and removes.</summary>
    public required AgentRevisionChangeSet ChangeSet { get; init; }

    /// <summary>Gets untrusted rationale, limited to 2048 characters.</summary>
    public string? Rationale { get; init; }

    /// <summary>Gets optional model strategic assessments.</summary>
    public IReadOnlyList<AgentPreviewStrategicAssessment>? StrategicAssessments { get; init; }

    /// <summary>Validates IDs, rationale length, and the removals-only constraint.</summary>
    public string? Validate(bool removalsOnly)
    {
        if (RunId == Guid.Empty || ChangeSet.BaseRevisionId == Guid.Empty)
        {
            return "Run and base revision IDs must be nonempty.";
        }

        if (ChangeSet.Adds.Concat(ChangeSet.Removes).Any(card => card.CardId == Guid.Empty))
        {
            return "Card IDs must be nonempty.";
        }

        if (Rationale?.Length > 2048)
        {
            return "Preview rationale must be at most 2048 characters.";
        }

        return removalsOnly && ChangeSet.Adds.Count > 0 ? "This run permits removals only." : null;
    }
}
