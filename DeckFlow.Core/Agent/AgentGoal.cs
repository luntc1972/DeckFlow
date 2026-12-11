namespace DeckFlow.Core.Agent;

/// <summary>
/// A prioritized user criterion; qualitative assessments are not measured gates.
/// </summary>
public sealed record AgentGoal
{
    /// <summary>Criterion kind.</summary>
    public AgentGoalKind Kind { get; init; }

    /// <summary>Role, package or qualitative goal subject, if applicable.</summary>
    public string? Subject { get; init; }

    /// <summary>User-defined priority; smaller numbers take precedence.</summary>
    public int Priority { get; init; }

    /// <summary>Measurement unit.</summary>
    public AgentGoalUnit Unit { get; init; }

    /// <summary>Desired direction.</summary>
    public AgentGoalDirection Direction { get; init; }

    /// <summary>Whether the criterion is a mandatory gate.</summary>
    public bool IsHard { get; init; }

    /// <summary>Minimum acceptable value in the specified unit.</summary>
    public decimal? Floor { get; init; }

    /// <summary>Maximum acceptable value in the specified unit.</summary>
    public decimal? Ceiling { get; init; }

    /// <summary>Explicit minimum desired improvement.</summary>
    public decimal? MinimumImprovement { get; init; }

    /// <summary>Explicit permitted regression.</summary>
    public decimal? RegressionTolerance { get; init; }
}
