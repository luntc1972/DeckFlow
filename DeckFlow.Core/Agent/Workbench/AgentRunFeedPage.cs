namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Contains a snapshot of the current feed position and any events returned by a read.</summary>
public sealed record AgentRunFeedPage
{
    /// <summary>Gets the current feed epoch.</summary>
    public Guid Epoch { get; init; }

    /// <summary>Gets the most recent sequence for the run, or zero for an empty feed.</summary>
    public long LatestSequence { get; init; }

    /// <summary>Gets whether the supplied cursor is invalid for the current feed.</summary>
    public bool ResyncRequired { get; init; }

    /// <summary>Gets the events in ascending sequence order.</summary>
    public IReadOnlyList<AgentRunFeedEvent> Events { get; init; } = [];
}
