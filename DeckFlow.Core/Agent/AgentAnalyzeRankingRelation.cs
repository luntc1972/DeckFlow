namespace DeckFlow.Core.Agent;

/// <summary>Relationship supported by the sealed goal evidence at a ranking position.</summary>
public enum AgentAnalyzeRankingRelation
{
    /// <summary>A single version at this position.</summary>
    Ordered,

    /// <summary>Versions have equal comparable goal evidence.</summary>
    Tied,

    /// <summary>Available evidence cannot establish an order or a tie.</summary>
    Incomparable
}
