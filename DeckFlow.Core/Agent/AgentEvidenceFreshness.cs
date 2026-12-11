namespace DeckFlow.Core.Agent;

/// <summary>
/// Freshness of an observation relative to its comparison window.
/// </summary>
public enum AgentEvidenceFreshness
{
    /// <summary>Freshness not established.</summary>
    Unknown = 0,

    /// <summary>Fresh within the comparison window.</summary>
    Fresh = 1,

    /// <summary>Outside the accepted window.</summary>
    Stale = 2
}
