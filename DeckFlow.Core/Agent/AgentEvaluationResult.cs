namespace DeckFlow.Core.Agent;

/// <summary>A candidate's disposition and the evidence behind it.</summary>
public sealed record AgentEvaluationResult
{
    /// <summary>Whether the proposed revision qualifies under the sealed policy.</summary>
    public required AgentEvaluationDecision Decision { get; init; }

    /// <summary>Explanation for the overall decision.</summary>
    public required string Reason { get; init; }

    /// <summary>Why the evaluation can stop, if a stopping condition applies.</summary>
    public AgentEvaluationStoppingReason? StoppingReason { get; init; }

    /// <summary>One result per sealed goal in priority order.</summary>
    public IReadOnlyList<AgentGoalEvaluation> Goals { get; init; } = [];

    /// <summary>Hard requirement results and inherited violation diagnostics.</summary>
    public IReadOnlyList<AgentEvaluationGate> Gates { get; init; } = [];

    /// <summary>Bounded evidence-backed neutral outcomes, regressions and qualitative trade-offs.</summary>
    public IReadOnlyList<AgentGoalEvaluation> TradeOffs { get; init; } = [];

    /// <summary>Whether a trim proposal moved toward the target count while preserving requirements.</summary>
    public bool TrimCountProgress { get; init; }
}
