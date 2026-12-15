namespace DeckFlow.Core.Agent;

/// <summary>Identifies the two revisions of a stored preview or registered analyze import.</summary>
public sealed record AgentGoalMeasurementTarget
{
    /// <summary>Gets the preview ID, or null to target the candidate's registered import.</summary>
    public string? PreviewId { get; init; }

    /// <summary>Gets the baseline revision ID.</summary>
    public required Guid BaselineRevisionId { get; init; }

    /// <summary>Gets the candidate revision ID.</summary>
    public required Guid CandidateRevisionId { get; init; }
}
