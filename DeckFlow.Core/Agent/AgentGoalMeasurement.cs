namespace DeckFlow.Core.Agent;

/// <summary>Contains either goal evidence or the reason a producer omitted it.</summary>
public sealed record AgentGoalMeasurement
{
    /// <summary>Gets the complete evidence produced for the goal, when available.</summary>
    public AgentEvidence<AgentGoalObservation>? Evidence { get; init; }

    /// <summary>Gets the producer's reason when evidence is unavailable.</summary>
    public string? OmissionReason { get; init; }
}
