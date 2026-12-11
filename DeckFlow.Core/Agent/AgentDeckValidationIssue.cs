namespace DeckFlow.Core.Agent;

/// <summary>A typed rule or constraint diagnostic with its affected identifier or detail.</summary>
public sealed record AgentDeckValidationIssue
{
    /// <summary>The rule or constraint involved.</summary>
    public required AgentDeckValidationReason Reason { get; init; }

    /// <summary>Diagnostic identifying the affected card or requirement.</summary>
    public required string Detail { get; init; }
}
