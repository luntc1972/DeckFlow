namespace DeckFlow.Core.CutLab;

/// <summary>Result of an EDHREC commander-theme card lookup.</summary>
/// <param name="Names">Deduplicated card names returned by EDHREC.</param>
/// <param name="Succeeded">Whether EDHREC supplied a usable theme page.</param>
public sealed record EdhrecThemeCardNamesResult(
    IReadOnlyList<string> Names,
    bool Succeeded);
