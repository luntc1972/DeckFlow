namespace DeckFlow.Core.Analysis.Primer;

/// <summary>
/// Represents a single selectable primer section.
/// </summary>
/// <param name="Id">Stable section identifier posted by the workflow form.</param>
/// <param name="Number">Section number shown in the UI.</param>
/// <param name="Title">Display title shown to the user.</param>
/// <param name="HelpText">Explains what good AI output for this section looks like.</param>
/// <param name="Group">Group this section belongs to.</param>
/// <param name="BracketGate">Null = available in all brackets; "cedh-only" = bracket 5 only; "casual-only" = brackets 1-4 only.</param>
public sealed record PrimerSectionEntry(
    string Id,
    int Number,
    string Title,
    string HelpText,
    string Group,
    string? BracketGate = null);
