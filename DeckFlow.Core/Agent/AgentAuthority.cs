namespace DeckFlow.Core.Agent;

/// <summary>
/// Provenance of a request or authored assertion.
/// </summary>
public enum AgentAuthority
{
    /// <summary>No authority established.</summary>
    Unknown = 0,

    /// <summary>Explicit user authority.</summary>
    User = 1,

    /// <summary>Model-authored, not authorization.</summary>
    Model = 2,

    /// <summary>Reported by an observation source.</summary>
    Source = 3
}
