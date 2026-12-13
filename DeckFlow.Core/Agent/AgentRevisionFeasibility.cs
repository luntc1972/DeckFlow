namespace DeckFlow.Core.Agent;

/// <summary>Copy removal bounds and proven conflicts for a revision under its sealed constraints.</summary>
public sealed record AgentRevisionFeasibility
{
    /// <summary>Gets the number of copies that violate at least one per-card restriction.</summary>
    public required long MandatoryRemovals { get; init; }

    /// <summary>Gets the known Game Changer excess after mandatory removals, floored at zero.</summary>
    public required long RemainingGameChangerExcess { get; init; }

    /// <summary>Gets the lower bound on removals required to clear the restrictions.</summary>
    public required long MinimumRequiredRemovals { get; init; }

    /// <summary>Gets the proven conflicts. An empty list means infeasibility was not established.</summary>
    public required IReadOnlyList<AgentDeckValidationIssue> Conflicts { get; init; }

    internal string DescribeConflicts() =>
        string.Join(" ", Conflicts.Select(conflict => $"{conflict.Reason} — {conflict.Detail}"));
}
