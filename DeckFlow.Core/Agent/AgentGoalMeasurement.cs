using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>Contains goal evidence and any later omission reason.</summary>
public sealed record AgentGoalMeasurement
{
    /// <summary>Gets the complete evidence produced for the goal, when available.</summary>
    public AgentEvidence<AgentGoalObservation>? Evidence { get; init; }

    /// <summary>Gets the producer's reason for the latest omission, including when earlier evidence was retained.</summary>
    public string? OmissionReason { get; init; }

    /// <summary>Indicates whether earlier evidence was retained after an omission.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Reused { get; init; }
}
