using DeckFlow.Core.Agent;
using DeckFlow.Core.Agent.Workbench;

namespace DeckFlow.Studio.ViewModels.Agent;

/// <summary>Holds editable, in-memory run setup values and the latest import result.</summary>
public sealed class AgentRunDraftState
{
    internal AgentDraftDeckSourceKind SourceKind { get; set; } = AgentDraftDeckSourceKind.DecklistText;
    internal string Source { get; set; } = "";
    internal AgentWorkbenchResult<AgentRunSpecDraft>? Import { get; set; }
    internal AgentMode Mode { get; set; } = AgentMode.Tune;
    internal AgentPoolMode Pool { get; set; } = AgentPoolMode.OriginalOnly;
    internal bool ApproveAllLegal { get; set; }
    internal int? GameChangerCap { get; set; }
    internal string PackageName { get; set; } = "";
    internal HashSet<Guid> PackageCards { get; } = [];
    internal int? BracketFloor { get; set; }
    internal int LineageDepth { get; set; } = 4;
    internal bool ImproveCastability { get; set; }
    internal string Strategy { get; set; } = "";
    internal HashSet<Guid> ProtectedCards { get; } = [];
    internal HashSet<Guid> ApprovedCards { get; } = [];
    internal AgentProvider Knowledge { get; set; } = AgentProvider.Local;
    internal HashSet<(AgentProvider Provider, AgentProviderData Data)> Permissions { get; } = [];
    internal int Observations { get; set; } = 10;
    internal int Proposals { get; set; } = 5;
    internal int Revisions { get; set; } = 2;
    internal int DurationMinutes { get; set; } = 30;
}
