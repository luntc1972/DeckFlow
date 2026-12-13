namespace DeckFlow.Core.Agent;

/// <summary>A hard requirement result or a conform diagnostic.</summary>
public sealed record AgentEvaluationGate
{
    /// <summary>Disposition of the check.</summary>
    public required AgentEvaluationGateStatus Status { get; init; }

    /// <summary>Evidence or policy behind the disposition.</summary>
    public required string Reason { get; init; }

    /// <summary>Deck validation reason when this check comes from common validation.</summary>
    public AgentDeckValidationReason? ValidationReason { get; init; }

    /// <summary>Typed run error when a sealed budget prevents acceptance.</summary>
    public AgentErrorCode? ErrorCode { get; init; }

    /// <summary>Zero-based goal position when this check comes from a hard goal.</summary>
    public int? GoalIndex { get; init; }
}
