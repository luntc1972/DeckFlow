namespace DeckFlow.Core.Agent;

/// <summary>
/// Permitted deck editing modes.
/// </summary>
public enum AgentMode
{
    /// <summary>Remove cards from the original pool.</summary>
    Trim = 0,

    /// <summary>Tune an existing deck.</summary>
    Tune = 1,

    /// <summary>Build from commander slots (milestone B).</summary>
    Build = 2,

    /// <summary>Analyze deck versions without applying or finalizing changes.</summary>
    Analyze = 3
}
