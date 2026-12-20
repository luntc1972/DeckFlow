namespace DeckFlow.Core.CutLab;

/// <summary>
/// Describes how strongly a pool card supports the checked plan profile.
/// </summary>
public sealed record CutLabPlanAffinity(
    IReadOnlyList<CutLabPlanAffinityTheme> OffPlanThemes,
    int Score,
    bool IsInCheckedCommanderTheme = false)
{
    /// <summary>Gets whether this card matches at least one checked plan signal.</summary>
    public bool IsOnPlan => Score > 0;

    /// <summary>Gets the affinity used when no plan evidence applies.</summary>
    public static CutLabPlanAffinity Neutral { get; } = new([], 0);
}
