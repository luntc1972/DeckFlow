using DeckFlow.Studio.Models.Agent;
using DeckFlow.Studio.ViewModels.Agent;

namespace DeckFlow.Studio.Services.Agent;

/// <summary>Remembers the Workbench's open run, setup wizard and deck grouping within a Studio circuit.</summary>
public sealed class AgentWorkbenchSessionState
{
    /// <summary>Gets or sets the last successfully opened run.</summary>
    public string? LastRunId { get; set; }

    /// <summary>Gets or sets the pending setup fields and their current wizard step.</summary>
    public (AgentRunDraftState Fields, int Step)? Draft { get; set; }

    /// <summary>Whether the owner has opened the setup wizard.</summary>
    public bool SetupVisible { get; set; }

    /// <summary>Gets or sets the owner's deck grouping preference.</summary>
    internal AgentDeckGroupMode DeckGroupMode { get; set; }

    internal bool DeckGroupModeInitialized { get; set; }
}
