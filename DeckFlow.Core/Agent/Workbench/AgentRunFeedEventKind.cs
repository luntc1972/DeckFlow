namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Describes changes observed in an agent run.</summary>
public enum AgentRunFeedEventKind
{
    /// <summary>A stored proposal version was observed.</summary>
    ProposalStored,

    /// <summary>A recorded decision was observed.</summary>
    DecisionRecorded
}
