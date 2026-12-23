namespace DeckFlow.Core.Agent;

/// <summary>A sealed goal and its bounds.</summary>
/// <param name="GoalIndex">Zero-based goal index in the run spec.</param>
/// <param name="Kind">Kind of goal.</param>
/// <param name="Subject">Allowlisted RoleCount subject, if supplied.</param>
/// <param name="SubjectText">Bounded, untrusted subject for other goals.</param>
/// <param name="Priority">Sealed priority.</param>
/// <param name="Unit">Unit of measurement.</param>
/// <param name="Direction">Direction of improvement.</param>
/// <param name="IsHard">Whether the goal is a hard requirement.</param>
/// <param name="Floor">Minimum acceptable value.</param>
/// <param name="Ceiling">Maximum acceptable value.</param>
/// <param name="MinimumImprovement">Minimum required improvement from the baseline.</param>
/// <param name="RegressionTolerance">Allowed regression from the baseline.</param>
public sealed record AgentContextGoal(
    int GoalIndex,
    AgentGoalKind Kind,
    string? Subject,
    AgentUntrustedText? SubjectText,
    int Priority,
    AgentGoalUnit Unit,
    AgentGoalDirection Direction,
    bool IsHard,
    decimal? Floor,
    decimal? Ceiling,
    decimal? MinimumImprovement,
    decimal? RegressionTolerance);
