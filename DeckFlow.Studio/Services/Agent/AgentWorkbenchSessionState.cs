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

    /// <summary>Gets or sets the ID of the pending setup draft.</summary>
    internal Guid DraftId { get; set; }
    internal Guid WizardId { get; set; } = Guid.NewGuid();
    internal (long Counter, Guid Writer) DraftRevision { get; set; }
    internal bool DraftSaveFailed { get; set; }
    internal bool DraftNeverSaved { get; set; }
    internal bool AllowMissingDraft { get; set; }
    internal bool DraftClearedForInitialize { get; set; }
    internal bool DraftMayBeMissing => AllowMissingDraft || DraftNeverSaved || DraftClearedForInitialize;
    internal bool DraftChangedElsewhere { get; set; }
    internal bool DraftRemovedElsewhere { get; set; }

    internal event Action? DraftPreparationChanged;

    internal void NotifyDraftPreparationChanged() => DraftPreparationChanged?.Invoke();

    /// <summary>Gets or sets whether the owner has opened the run setup wizard.</summary>
    public bool SetupVisible { get; set; }

    /// <summary>Gets or sets the owner's deck grouping preference.</summary>
    internal AgentDeckGroupMode DeckGroupMode { get; set; }

    internal bool DeckGroupModeInitialized { get; set; }
}
