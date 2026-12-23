namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Describes a stored revision and its available evaluation.</summary>
public sealed record AgentRunRevisionDetail
{
    /// <summary>Gets the card detail state for the revision.</summary>
    public AgentCardDetailState CardDetailState { get; init; }

    /// <summary>Gets whether category data was available when the run was initialized.</summary>
    public bool CategoryDataAvailable { get; init; }

    /// <summary>Gets the revision lineage entry.</summary>
    public required AgentRunRevisionLineageEntry Lineage { get; init; }

    /// <summary>Gets the stored deck snapshot with names when resolvable.</summary>
    public IReadOnlyList<AgentRunDeckEntry> Decklist { get; init; } = [];

    /// <summary>Gets the stored evaluation when available.</summary>
    public AgentEvaluationResult? Evaluation { get; init; }
}
