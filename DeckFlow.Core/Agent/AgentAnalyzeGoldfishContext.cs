namespace DeckFlow.Core.Agent;

/// <summary>The stored goldfish observation summary for an eligible version.</summary>
public sealed record AgentAnalyzeGoldfishContext
{
    /// <summary>Version addressed by this context.</summary>
    public required Guid VersionId { get; init; }

    /// <summary>Stored observation ID when available.</summary>
    public Guid? EvidenceId { get; init; }

    /// <summary>Status of the latest observation when available.</summary>
    public AgentEvidenceStatus? Status { get; init; }

    /// <summary>Stored simulation summary when available.</summary>
    public AgentGoldfishResult? Summary { get; init; }
}
