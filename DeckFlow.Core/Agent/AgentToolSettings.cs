namespace DeckFlow.Core.Agent;

/// <summary>
/// Sealed tool configuration; bracket is an unverified tool argument.
/// </summary>
public sealed record AgentToolSettings
{
    /// <summary>Optional bracket argument for tools, not a compliance assertion.</summary>
    public int? Bracket { get; init; }

    /// <summary>Optional deterministic random seed.</summary>
    public int? Seed { get; init; }

    /// <summary>Feature settings used by tools.</summary>
    public IReadOnlyDictionary<string, bool> FeatureFlags { get; init; } = new Dictionary<string, bool>();

    /// <summary>Normalized tool parameter settings.</summary>
    public IReadOnlyDictionary<string, string> Parameters { get; init; } = new Dictionary<string, string>();
}
