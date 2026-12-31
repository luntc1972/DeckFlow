using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;
using DeckFlow.Studio.Services.Agent;

namespace DeckFlow.Studio.ViewModels.Agent;

/// <summary>Holds editable, in-memory run setup values and the latest import result.</summary>
public sealed class AgentRunDraftState
{
    internal AgentDraftDeckSourceKind SourceKind { get; set; } = AgentDraftDeckSourceKind.Url;
    internal string Source { get; set; } = "";
    internal AgentWorkbenchResult<AgentRunSpecDraft>? Import { get; set; }
    internal AgentCliFailure? ImportFailure { get; set; }
    internal int SourceVersion { get; private set; }
    internal bool IsDrafting { get; set; }
    internal AgentRunInitializePhase InitializePhase { get; set; }
    internal AgentRunInitializationResult? InitializeResult { get; set; }
    internal AgentCliFailure? InitializeFailure { get; set; }
    internal bool LibraryChecked { get; set; }

    internal void ClearImport()
    {
        SourceVersion++;
        Import = null;
        ImportFailure = null;
        CommanderColors = null;
        AddedCards.Clear();
        ProtectedCards.Clear();
        ApprovedCards.Clear();
        ApproveAllLegal = false;
        PackageName = "";
        PackageCards.Clear();
    }

    internal AgentMode Mode { get; set; } = AgentMode.Tune;
    internal AgentPoolMode? Pool { get; set; }
    internal bool ApproveAllLegal { get; set; }
    internal int? GameChangerCap { get; set; }
    internal string PackageName { get; set; } = "";
    internal HashSet<Guid> PackageCards { get; } = [];
    internal int? BracketFloor { get; set; }
    internal bool ImproveCastability { get; set; }
    internal string Strategy { get; set; } = "";
    internal HashSet<Guid> ProtectedCards { get; } = [];
    internal HashSet<Guid> ApprovedCards { get; } = [];
    internal List<AgentAddedCard> AddedCards { get; } = [];
    internal IReadOnlyList<string>? CommanderColors { get; set; }
    internal AgentProvider Knowledge { get; set; } = AgentProvider.Local;
    internal HashSet<(AgentProvider Provider, AgentProviderData Data)> Permissions { get; } = [];
    internal string ObservationsText { get; set; } = "30";
    internal string ProposalsText { get; set; } = "10";
    internal string RevisionsText { get; set; } = "5";
    internal string DurationMinutesText { get; set; } = "240";

    internal int? Observations => ParseBudgetValue(ObservationsText);
    internal int? Proposals => ParseBudgetValue(ProposalsText);
    internal int? Revisions => ParseBudgetValue(RevisionsText);
    internal int? DurationMinutes => ParseBudgetValue(DurationMinutesText);

    private static int? ParseBudgetValue(string text) =>
        int.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : null;
}
