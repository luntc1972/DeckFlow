namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Requests rejection of a stored preview.</summary>
public sealed record AgentRejectRequest
{
    /// <summary>Gets the target run ID.</summary>
    public required Guid RunId { get; init; }

    /// <summary>Gets the proposal view shown to the owner.</summary>
    public required AgentProposalViewToken View { get; init; }

    /// <summary>Gets the raw untrusted rationale, including leading and trailing whitespace.</summary>
    public required string Rationale { get; init; }

    /// <summary>Validates the raw rationale and required IDs without trimming.</summary>
    public string? Validate()
    {
        if (RunId == Guid.Empty || View is null || View.PreviewId == default)
        {
            return "A nonempty run ID and a valid preview ID are required.";
        }

        if (View.CurrentRevisionId == Guid.Empty)
        {
            return "A nonempty current revision ID is required.";
        }

        return string.IsNullOrWhiteSpace(Rationale) || Rationale.Length > 2048
            ? "Reject rationale must be between 1 and 2048 characters and contain non-whitespace text."
            : null;
    }
}
