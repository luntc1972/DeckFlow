using DeckFlow.Core.CutLab;
using DeckFlow.Web.Services.CutLab;

namespace DeckFlow.CLI.Agent;

/// <summary>Supplies the existing unavailable result for EDHREC theme lookups in sealed runs.</summary>
internal sealed class AgentObservationEdhrecTheme(Action<string> onSuppressed) : IEdhrecCommanderThemeService
{
    /// <inheritdoc />
    public Task<EdhrecThemeResult> GetCommanderThemesAsync(string commanderName, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        onSuppressed("EDHREC commander themes were suppressed.");
        return Task.FromResult(new EdhrecThemeResult([], true));
    }

    /// <inheritdoc />
    public Task<EdhrecThemeCardNamesResult> GetThemeCardNamesAsync(string commanderName, string themeSlug,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        onSuppressed("EDHREC commander themes were suppressed.");
        return Task.FromResult(new EdhrecThemeCardNamesResult([], false));
    }
}
