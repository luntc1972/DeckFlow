namespace DeckFlow.Core.Agent.Workbench;

/// <summary>Distinguishes the supported in-memory draft inputs.</summary>
public enum AgentDraftDeckSourceKind
{
    /// <summary>An HTTP(S) deck source URL.</summary>
    Url,

    /// <summary>Inline decklist text.</summary>
    DecklistText
}
