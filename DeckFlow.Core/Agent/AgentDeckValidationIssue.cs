namespace DeckFlow.Core.Agent;

/// <summary>A typed rule or constraint diagnostic with its affected identifier or detail.</summary>
public sealed record AgentDeckValidationIssue
{
    /// <summary>The rule or constraint involved.</summary>
    public required AgentDeckValidationReason Reason { get; init; }

    /// <summary>Diagnostic identifying the affected card or requirement.</summary>
    public required string Detail { get; init; }

    /// <summary>Gets the canonical offender when a failure identifies a specific card.</summary>
    public Guid? CardId { get; init; }

    /// <summary>Gets the quantity that violates the restriction for this offender.</summary>
    public long? ViolatingQuantity { get; init; }
}
