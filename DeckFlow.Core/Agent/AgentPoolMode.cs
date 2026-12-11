namespace DeckFlow.Core.Agent;

/// <summary>
/// Candidate sources permitted by a pool seal.
/// </summary>
public enum AgentPoolMode
{
    /// <summary>Original deck quantities only.</summary>
    OriginalOnly = 0,

    /// <summary>A user-approved list with quantities.</summary>
    ApprovedList = 1,

    /// <summary>All legal cards, explicitly user-approved.</summary>
    AllLegal = 2
}
