namespace DeckFlow.Core.Agent;

/// <summary>
/// Defines goal-kind sets used by measurement producers and built-in assessment.
/// </summary>
internal static class AgentGoalKinds
{
    /// <summary>
    /// Returns whether a goal kind can be measured by a goal measurement producer.
    /// </summary>
    internal static bool IsProducerMeasured(AgentGoalKind kind) =>
        kind is AgentGoalKind.RoleCount or AgentGoalKind.Castability or AgentGoalKind.Bracket;

    /// <summary>
    /// Returns whether a goal kind can be assessed by the built-in workflow.
    /// </summary>
    internal static bool IsBuiltInAssessed(AgentGoalKind kind) =>
        IsProducerMeasured(kind) || kind == AgentGoalKind.StrategicAssessment;
}
