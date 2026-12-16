namespace DeckFlow.Core.Agent;

/// <summary>Identifies whether model strategic judgments contributed to a ranking group's order.</summary>
public enum AgentAnalyzeRankingBasis
{
    /// <summary>No model strategic judgment contributed to the group's order.</summary>
    Measured,

    /// <summary>A model strategic judgment contributed to the group's order.</summary>
    ModelJudgment
}
