namespace DeckFlow.Core.Agent;

/// <summary>The kind of candidate board supplied by the run spec.</summary>
public enum AgentCandidateBoardKind
{
    /// <summary>An Archidekt maybeboard.</summary>
    Maybeboard = 0,

    /// <summary>A Moxfield sideboard.</summary>
    Sideboard = 1,

    /// <summary>A Moxfield considering board.</summary>
    Considering = 2
}
