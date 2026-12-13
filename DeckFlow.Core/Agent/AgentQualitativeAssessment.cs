namespace DeckFlow.Core.Agent;

/// <summary>A qualitative judgment about how a revision serves a sealed strategic goal.</summary>
public enum AgentQualitativeAssessment
{
    /// <summary>Evidence indicates the revision works against the goal.</summary>
    Unfavorable,

    /// <summary>Evidence supports a neutral assessment.</summary>
    Neutral,

    /// <summary>Evidence indicates the revision serves the goal.</summary>
    Favorable
}
