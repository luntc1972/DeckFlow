namespace DeckFlow.Core.Analysis.Primer;

/// <summary>
/// Groups related primer sections under a shared collapsible heading.
/// </summary>
/// <param name="Id">Stable group identifier.</param>
/// <param name="Label">Display label for the group.</param>
/// <param name="Sections">Sections included in the group.</param>
public sealed record PrimerSectionGroup(
    string Id,
    string Label,
    IReadOnlyList<PrimerSectionEntry> Sections);
