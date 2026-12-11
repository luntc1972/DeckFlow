namespace DeckFlow.Core.Agent;

/// <summary>
/// Completeness of the normalized observation.
/// </summary>
public enum AgentEvidenceCompleteness
{
    /// <summary>Completeness not established.</summary>
    Unknown = 0,

    /// <summary>Complete for the requested scope.</summary>
    Complete = 1,

    /// <summary>Incomplete for the requested scope.</summary>
    Partial = 2
}
