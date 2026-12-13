using System.Text.Json.Serialization;

namespace DeckFlow.Core.Agent;

/// <summary>Validation result retaining both known violations and missing evidence.</summary>
public sealed record AgentDeckValidationResult
{
    /// <summary>The overall outcome; missing required evidence blocks verification.</summary>
    public required AgentDeckValidationStatus Status { get; init; }

    /// <summary>The deck's total quantity, including command-zone cards.</summary>
    public required long TotalCardCount { get; init; }

    /// <summary>Known rule and constraint violations.</summary>
    public required IReadOnlyList<AgentDeckValidationIssue> Failures { get; init; }

    /// <summary>Checks that could not be verified from the supplied facts.</summary>
    public required IReadOnlyList<AgentDeckValidationIssue> Unknowns { get; init; }

    /// <summary>Independent Game Changer cap result when the run seals a cap.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AgentGameChangerCapResult? GameChangerCap { get; init; }

    /// <summary>Gets the feasibility bounds and conflicts for revision workflow validation.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AgentRevisionFeasibility? Feasibility { get; init; }
}
