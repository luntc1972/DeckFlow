namespace DeckFlow.Core.Agent;

/// <summary>A durable failure or partial result from an observation.</summary>
public sealed record AgentObservationHealth
{
    /// <summary>Knowledge provider selected for the run.</summary>
    public required AgentProvider Source { get; init; }

    /// <summary>Tool that attempted the observation.</summary>
    public required string Tool { get; init; }

    /// <summary>Hash of the attempted tool parameters.</summary>
    public required string ParameterHash { get; init; }

    /// <summary>Hashed commander names when this result depends on their category knowledge.</summary>
    public IReadOnlyList<string> KnowledgeDependencies { get; init; } = [];

    /// <summary>Whether failure affected the shared knowledge provider.</summary>
    public bool AffectsKnowledgeSource { get; init; }

    /// <summary>Time at which the outcome was observed.</summary>
    public DateTimeOffset ObservedAt { get; init; }

    /// <summary>Recorded failure or partial status.</summary>
    public AgentEvidenceStatus Status { get; init; }

    /// <summary>Bounded, credential-free reason to carry into dependent reports.</summary>
    public required string Reason { get; init; }
}
