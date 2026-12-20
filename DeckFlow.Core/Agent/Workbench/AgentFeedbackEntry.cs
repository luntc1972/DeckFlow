namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Carries feedback about a run, preview, or revision.</summary>
public sealed record AgentFeedbackEntry
{
    /// <summary>Gets the run ID.</summary>
    public required Guid RunId { get; init; }

    /// <summary>Gets the referenced preview ID, if any.</summary>
    public AgentPreviewId? PreviewId { get; init; }

    /// <summary>Gets the referenced revision ID, if any.</summary>
    public Guid? RevisionId { get; init; }

    /// <summary>Gets the feedback kind.</summary>
    public AgentFeedbackKind Kind { get; init; }

    /// <summary>Gets the feedback as untrusted text.</summary>
    public required string Text { get; init; }

    /// <summary>Gets the feedback schema version.</summary>
    public required int SchemaVersion { get; init; }

    /// <summary>Validates the required run ID and any provided preview or revision ID.</summary>
    public string? Validate() => RunId == Guid.Empty || RevisionId == Guid.Empty || PreviewId is { Value: null }
        ? "Feedback IDs must be nonempty."
        : null;
}
