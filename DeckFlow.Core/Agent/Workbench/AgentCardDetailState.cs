namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Indicates whether the initial catalog supplied card details.</summary>
public enum AgentCardDetailState
{
    /// <summary>The catalog, marker, or revision could not be read.</summary>
    Unreadable = 0,

    /// <summary>The initial catalog predates stored card details.</summary>
    NotStored,

    /// <summary>The initial catalog has a readable card details marker.</summary>
    Available
}
