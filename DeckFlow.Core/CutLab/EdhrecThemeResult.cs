namespace DeckFlow.Core.CutLab;

/// <summary>Result of an EDHREC commander-theme lookup.</summary>
/// <param name="Themes">Themes returned by EDHREC.</param>
/// <param name="IsUnavailable">Whether the upstream result was unavailable.</param>
public sealed record EdhrecThemeResult(
    IReadOnlyList<CutLabCommanderTheme> Themes,
    bool IsUnavailable);
