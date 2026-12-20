using Microsoft.Extensions.Logging;

namespace DeckFlow.Core.CutLab;

/// <summary>Host-neutral plan-theme orchestration: fail-open theme lookup and default preselection.</summary>
public static class CutLabPlanThemes
{
    // Why: planning retained these product defaults for unobtrusive initial selection.
    /// <summary>Minimum deck-count share a theme needs to be preselected by default.</summary>
    public const double PreselectMinimumShare = 0.05;

    // Why: planning retained these product defaults for unobtrusive initial selection.
    /// <summary>Maximum number of themes preselected by default.</summary>
    public const int PreselectMaximumThemes = 3;

    /// <summary>Picks the themes checked by default for a commander's first plan presentation.</summary>
    /// <param name="themes">The commander's themes in provider order.</param>
    /// <returns>At most <see cref="PreselectMaximumThemes"/> themes whose deck share meets <see cref="PreselectMinimumShare"/>.</returns>
    public static IReadOnlyList<CutLabCommanderTheme> SelectDefaultThemes(IReadOnlyList<CutLabCommanderTheme> themes)
    {
        var total = themes.Sum(x => x.DeckCount);
        return total <= 0 ? [] : themes.Where(x => (double)x.DeckCount / total >= PreselectMinimumShare).Take(PreselectMaximumThemes).ToList();
    }

    /// <summary>Fetches the first commander's themes, reporting an unavailable result instead of throwing on provider failure.</summary>
    /// <param name="themeService">Theme provider for the host.</param>
    /// <param name="logger">Logger for the swallowed provider failure.</param>
    /// <param name="commanderNames">Resolved commander names. Only the first is looked up.</param>
    /// <param name="cancellationToken">Cancellation token. Cancellation is never swallowed.</param>
    /// <returns>The provider result, or an empty unavailable result when no commander exists or the lookup fails.</returns>
    public static async Task<EdhrecThemeResult> FetchPlanThemeResultAsync(
        IEdhrecCommanderThemeService themeService,
        ILogger logger,
        IReadOnlyList<string> commanderNames,
        CancellationToken cancellationToken)
    {
        string? commanderName = commanderNames.Count > 0 ? commanderNames[0] : null;
        if (string.IsNullOrWhiteSpace(commanderName))
        {
            return new EdhrecThemeResult([], true);
        }

        try
        {
            return await themeService.GetCommanderThemesAsync(commanderName, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Cut Lab: plan EDHREC theme lookup failed; continuing unavailable.");
            return new EdhrecThemeResult([], true);
        }
    }
}
