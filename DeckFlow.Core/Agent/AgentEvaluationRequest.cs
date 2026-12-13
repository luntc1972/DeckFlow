namespace DeckFlow.Core.Agent;

/// <summary>Inputs to a pure comparison against the sealed policy.</summary>
public sealed record AgentEvaluationRequest
{
    /// <summary>The run's sealed goals and constraints.</summary>
    public required AgentRunSpec Spec { get; init; }

    /// <summary>The revision against which progress is assessed.</summary>
    public required AgentEvaluationRevision Baseline { get; init; }

    /// <summary>The proposed revision, if an edit was proposed.</summary>
    public AgentEvaluationRevision? Candidate { get; init; }

    /// <summary>Whether the evaluated revision must meet all finalization requirements.</summary>
    public bool IsFinal { get; init; }

    internal bool ConformProgress { get; init; }

    internal bool IsModelRollback { get; init; }

    /// <summary>Inclusive start of the common evidence observation window.</summary>
    public DateTimeOffset EvidenceWindowStart { get; init; }

    /// <summary>Inclusive end of the common evidence observation window.</summary>
    public DateTimeOffset EvidenceWindowEnd { get; init; }

    /// <summary>Time at which the candidate's budget eligibility is assessed.</summary>
    public DateTimeOffset EvaluatedAt { get; init; }

    /// <summary>Charged operations at evaluation time, before any acceptance of the proposed revision.</summary>
    public AgentCost? ChargedCost { get; init; }

    /// <summary>Whether the caller exhausted its candidate search or budget.</summary>
    public bool SearchExhausted { get; init; }
}
