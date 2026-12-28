namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Identifies a proposal version or a decision observed in an agent run.</summary>
public sealed record AgentRunFeedEvent
{
    /// <summary>Gets the event sequence, starting at one for each run.</summary>
    public long Sequence { get; init; }

    /// <summary>Gets the type of change observed.</summary>
    public AgentRunFeedEventKind Kind { get; init; }

    /// <summary>Gets the preview identifier for a proposal event, or null for a decision event.</summary>
    public string? PreviewId { get; init; }

    /// <summary>Gets the recorded decision's revision identifier, or null for a proposal event.</summary>
    public Guid? RevisionId { get; init; }
}
