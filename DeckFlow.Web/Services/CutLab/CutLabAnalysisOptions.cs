using DeckFlow.Web.Models.CutLab;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Explicit inputs for <see cref="ICutLabAnalysisService.AnalyzeAsync"/>; every field has a headless default.</summary>
public sealed record CutLabAnalysisOptions
{
    /// <summary>Primary plan for the intended finished deck.</summary>
    public string PrimaryPlan { get; init; } = string.Empty;

    /// <summary>Optional secondary plan; blank values are stored as null.</summary>
    public string? SecondaryPlan { get; init; }

    /// <summary>Checked generic plan-strategy slugs.</summary>
    public IReadOnlyList<string> PlanStrategies { get; init; } = [];

    /// <summary>Checked EDHREC commander-theme slugs.</summary>
    public IReadOnlyList<string> PlanThemes { get; init; } = [];

    /// <summary>Optional selected deck archetype slug.</summary>
    public string? PlanArchetype { get; init; }

    /// <summary>Optional target Commander bracket.</summary>
    public int? Bracket { get; init; }

    /// <summary>Desired play experience for the finished deck.</summary>
    public string PlayExperience { get; init; } = string.Empty;

    /// <summary>True when sideboard entries join the analyzed pool as trim candidates.</summary>
    public bool IncludeSideboard { get; init; }

    /// <summary>True when maybeboard entries join the analyzed pool as trim candidates.</summary>
    public bool IncludeMaybeboard { get; init; }

    /// <summary>True when the source could not supply the requested extra boards, so exemptions apply to pool validation.</summary>
    public bool IncludedBoardsUnavailable { get; init; }

    /// <summary>Explicit commander selection when automatic inference is ambiguous.</summary>
    public string SelectedCommander { get; init; } = string.Empty;

    /// <summary>
    /// Prior working-session state. Null starts a fresh session on the current bracket scale,
    /// matching an empty hidden-field round trip.
    /// </summary>
    public CutLabState? PriorState { get; init; }
}
