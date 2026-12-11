namespace DeckFlow.Core.Agent;

/// <summary>
/// Kinds of data permitted to cross a provider boundary.
/// </summary>
public enum AgentProviderData
{
    /// <summary>Canonical card name.</summary>
    CardName = 0,

    /// <summary>Canonical commander name.</summary>
    CommanderName = 1,

    /// <summary>Canonical card identifier (where supported).</summary>
    CardId = 2
}
