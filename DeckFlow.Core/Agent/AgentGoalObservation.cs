namespace DeckFlow.Core.Agent;

/// <summary>A normalized observation for one sealed goal on one exact revision.</summary>
public sealed record AgentGoalObservation
{
    /// <summary>Measured value in the sealed goal's units, when supported.</summary>
    public decimal? Value { get; init; }

    /// <summary>Qualitative judgment when the goal is a strategic assessment.</summary>
    public AgentQualitativeAssessment? Assessment { get; init; }

    /// <summary>Evidence-based explanation of the observation.</summary>
    public string? Reason { get; init; }
}
