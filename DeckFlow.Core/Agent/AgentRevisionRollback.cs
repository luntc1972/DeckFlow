namespace DeckFlow.Core.Agent;

/// <summary>A restored revision and its evaluation against the sealed run.</summary>
public sealed record AgentRevisionRollback
{
    /// <summary>Gets the immutable ancestor restored as current.</summary>
    public required AgentDeckRevision Revision { get; init; }

    /// <summary>Gets the evaluation of the restored deck, including any violations.</summary>
    public required AgentEvaluationResult Evaluation { get; init; }
}
