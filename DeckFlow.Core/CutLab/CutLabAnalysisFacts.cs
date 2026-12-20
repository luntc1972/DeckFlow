namespace DeckFlow.Core.CutLab;

/// <summary>
/// Portable facts produced by one Cut Lab analysis. Carries no page presentation: card text and combo
/// badge views are assembled by the Web adapter, and agent transport is assembled by the CLI.
/// </summary>
public sealed record CutLabAnalysisFacts
{
    /// <summary>The resolved working-session state.</summary>
    public CutLabState? State { get; init; }

    /// <summary>Non-commander pool count used by the 101-150 validation gate.</summary>
    public int CardCount { get; init; }

    /// <summary>Per-board counts used for shared breakdown rendering and validation.</summary>
    public BoardCounts BoardCounts { get; init; } = new();

    /// <summary>Commander banned-card names present in the analyzed pool.</summary>
    public IReadOnlyList<string> BannedCardsPresent { get; init; } = [];

    /// <summary>True when the current pool has no banned cards.</summary>
    public bool IsLegal { get; init; }

    /// <summary>True when a commander must be selected manually before proceeding.</summary>
    public bool CommanderSelectionRequired { get; init; }

    /// <summary>Commander-eligible card choices offered when manual selection is required.</summary>
    public IReadOnlyList<string> CommanderChoices { get; init; } = [];

    /// <summary>Non-blocking warnings collected during analysis.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>True when combo lookup completed successfully for this result.</summary>
    public bool ComboDataAvailable { get; init; }

    /// <summary>True when category lookup completed successfully for this result.</summary>
    public bool CategoryDataAvailable { get; init; }

    /// <summary>Commander trigger families activated for this deck.</summary>
    public IReadOnlyList<string> ActiveTriggerFamilies { get; init; } = [];

    /// <summary>Per-card structural role assignments keyed by card name.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> RoleAssignmentsByCardName { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Effective roles sourced from oracle tags, keyed by card name.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> TagSourcedRolesByCardName { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Resolved role-floor rows, including default provenance and user overrides.</summary>
    public IReadOnlyList<CutLabResolvedFloor> ResolvedFloors { get; init; } = [];

    /// <summary>Computed structural findings for the current pool.</summary>
    public CutLabStructuralFindingsResult Findings { get; init; } =
        new([], ComboDataAvailable: false, CategoryDataAvailable: false);

    /// <summary>The server-computed deltas for the next proposal.</summary>
    public CutLabProposalDeltas? InitialProposalDeltas { get; init; }

    /// <summary>The server-computed metric snapshot for the current derived working list.</summary>
    public CutLabMetricSnapshot? CurrentSnapshot { get; init; }

    /// <summary>Actual lands in the current working-pool simulation, when available.</summary>
    public int? CurrentActualLands { get; init; }

    /// <summary>Target lands in the current working-pool simulation, when available.</summary>
    public double? CurrentTargetLands { get; init; }

    /// <summary>True when the commander-aware floor defaults layer is enabled for this analysis.</summary>
    public bool CommanderFloorsEnabled { get; init; }

    /// <summary>User-facing error for a hard failure, null on success.</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>True when a result state is available.</summary>
    public bool HasResult { get; init; }

    /// <summary>All known EDHREC commander themes for the resolved commander, ordered by deck count descending.</summary>
    public IReadOnlyList<CutLabCommanderTheme> AvailableCommanderThemes { get; init; } = [];

    /// <summary>True when the EDHREC commander-theme lookup was unavailable.</summary>
    public bool CommanderThemesUnavailable { get; init; }
}
