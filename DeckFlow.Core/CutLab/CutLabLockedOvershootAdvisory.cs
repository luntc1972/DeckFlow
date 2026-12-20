namespace DeckFlow.Core.CutLab;

/// <summary>Read-only suggestion list for locked-card overshoot states.</summary>
public sealed record CutLabLockedOvershootAdvisory(
    int CardsOverTarget,
    int HiddenCount,
    IReadOnlyList<CutLabLockedOvershootGroup> Groups);
