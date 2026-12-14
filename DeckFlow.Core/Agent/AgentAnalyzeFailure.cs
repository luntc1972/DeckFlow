namespace DeckFlow.Core.Agent;

/// <summary>Validation gates that prevent an analyze version from entering the ranking.</summary>
public sealed record AgentAnalyzeFailure
{
    /// <summary>Version excluded from the ranking.</summary>
    public required Guid VersionId { get; init; }

    /// <summary>Known violations of sealed validation gates.</summary>
    public required IReadOnlyList<AgentEvaluationGate> Violations { get; init; }

    /// <summary>Required checks that could not be verified.</summary>
    public required IReadOnlyList<AgentEvaluationGate> Unknowns { get; init; }
}
