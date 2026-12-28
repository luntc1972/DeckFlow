using DeckFlow.Core.Agent;

namespace DeckFlow.Studio.Models.Agent;

/// <summary>A validation gate or goal measurement.</summary>
/// <param name="Label">The gate or goal name.</param>
/// <param name="Status">The status for display.</param>
/// <param name="Before">The baseline value when available.</param>
/// <param name="After">The candidate or current value when available.</param>
/// <param name="Unit">The unit of the displayed values.</param>
public sealed record AgentEvaluationRow(
    string Label,
    AgentDisplayStatus Status,
    string? Before,
    string? After,
    AgentGoalUnit Unit)
{
    /// <summary>Gets the backend explanation for the evaluation, when supplied.</summary>
    public string? Detail { get; init; }

    /// <summary>The sealed target for a goal row.</summary>
    public string Target { get; init; } = "";

    /// <summary>The stable identifier for a row in a proposal.</summary>
    public string? RowId { get; init; }
}
