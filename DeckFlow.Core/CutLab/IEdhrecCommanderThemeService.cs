namespace DeckFlow.Core.CutLab;

/// <summary>Loads commander themes and their cards from EDHREC's static JSON pages.</summary>
public interface IEdhrecCommanderThemeService
{
    /// <summary>Gets ordered commander themes, returning unavailable data on upstream failure.</summary>
    Task<EdhrecThemeResult> GetCommanderThemesAsync(string commanderName, CancellationToken cancellationToken = default);
    /// <summary>Gets deduplicated card names and fetch availability for one commander theme.</summary>
    Task<EdhrecThemeCardNamesResult> GetThemeCardNamesAsync(string commanderName, string themeSlug, CancellationToken cancellationToken = default);
}
