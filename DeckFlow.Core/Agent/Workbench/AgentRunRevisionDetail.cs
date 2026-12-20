namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Describes a stored revision and its available evaluation.</summary>
public sealed record AgentRunRevisionDetail
{
    /// <summary>Gets the revision lineage entry.</summary>
    public required AgentRunRevisionLineageEntry Lineage { get; init; }

    /// <summary>Gets the stored deck snapshot with names when resolvable.</summary>
    public IReadOnlyList<AgentRunDeckEntry> Decklist { get; init; } = [];

    /// <summary>Gets the stored evaluation when available.</summary>
    public AgentEvaluationResult? Evaluation { get; init; }
}
