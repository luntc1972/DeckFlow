namespace DeckFlow.Core.Agent;

/// <summary>Identifies the observation source and its configuration without storing credentials or paths.</summary>
public sealed record AgentObservationSourceContext
{
    /// <summary>The run's selected knowledge provider.</summary>
    public required AgentProvider Source { get; init; }

    /// <summary>Hash of the source origin and resolved host directories.</summary>
    public required string ContextHash { get; init; }

    /// <summary>Credential-free production category origin, when configured.</summary>
    public string? RemoteEndpoint { get; init; }
}
