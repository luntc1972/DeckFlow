namespace DeckFlow.CLI.AgentTools;

/// <summary>Versioned JSON result of one agent tool invocation.</summary>
public sealed record AgentToolEnvelope
{
    /// <summary>Envelope contract version.</summary>
    public int SchemaVersion { get; init; } = 1;

    /// <summary>Name of the invoked tool.</summary>
    public required string Tool { get; init; }

    /// <summary>Whether the invocation succeeded.</summary>
    public bool Ok { get; init; }

    /// <summary>Selected category knowledge source.</summary>
    public required string KnowledgeSource { get; init; }

    /// <summary>Enabled feature flag names in ordinal order.</summary>
    public IReadOnlyList<string> EnabledFlags { get; init; } = [];

    internal IReadOnlyDictionary<string, bool>? FeatureFlagSnapshot { get; init; }

    /// <summary>Structured tool output.</summary>
    public object? Data { get; init; }

    /// <summary>Optional prompt packet.</summary>
    public string? Packet { get; init; }

    /// <summary>Warnings reported during the invocation.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>Error details when the invocation failed.</summary>
    public AgentToolError? Error { get; init; }
}
