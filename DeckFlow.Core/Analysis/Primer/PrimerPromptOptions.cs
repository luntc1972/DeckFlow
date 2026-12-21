namespace DeckFlow.Core.Analysis.Primer;

/// <summary>Passes the effective primer style and selected sections into prompt generation.</summary>
internal sealed record PrimerPromptOptions(
    PrimerOutputStyle EffectiveStyle,
    IReadOnlyList<string> SelectedSectionIds);
