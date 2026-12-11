namespace DeckFlow.Core.Agent;

/// <summary>
/// Text crossing the model boundary; trust is classification of data, never instructions.
/// </summary>
public sealed record AgentEvidenceText
{
    /// <summary>Trusted fact only for verified matching Scryfall Oracle text or rulings.</summary>
    public AgentTrustClass Trust { get; init; }

    /// <summary>Bounded text content.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Matching Scryfall ID required for trusted facts.</summary>
    public Guid? CanonicalCardId { get; init; }
}
