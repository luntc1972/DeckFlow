using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>A durable charge against a run's sealed budget.</summary>
public sealed record AgentReservation
{
    /// <summary>Gets the unique reservation identifier.</summary>
    public required Guid ReservationId { get; init; }

    /// <summary>Gets the charged operation.</summary>
    public required AgentOperation Operation { get; init; }

    /// <summary>Gets the cost charged when the reservation was created.</summary>
    public required AgentCost Cost { get; init; }

    /// <summary>Gets the time the cost was reserved.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Gets the recorded outcome.</summary>
    public AgentReservationStatus Status { get; init; }

    /// <summary>Gets the change-set hash associated with a write-ahead revision preview.</summary>
    public string? PreviewKey { get; init; }

    /// <summary>Gets the revision pair bound to a goal measurement reservation.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AgentGoalMeasurementTarget? GoalMeasurementTarget { get; init; }
}
