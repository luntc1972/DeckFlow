using DeckFlow.Core.Filtering;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Loading;
using DeckFlow.Core.Models;

namespace DeckFlow.Core.Diffing;

/// <summary>
/// Loads deck inputs from either site, validates Commander deck size, and produces compare results.
/// </summary>
public sealed class DeckSyncService : IDeckSyncService
{
    private readonly IDeckEntryLoader _deckEntryLoader;

    /// <summary>
    /// Creates a new instance that relies on the shared deck loader.
    /// </summary>
    /// <param name="deckEntryLoader">Shared loader used to parse and validate decks.</param>
    public DeckSyncService(IDeckEntryLoader deckEntryLoader)
    {
        _deckEntryLoader = deckEntryLoader;
    }

    /// <summary>
    /// Compares the two decks based on the supplied request.
    /// </summary>
    /// <param name="request">Deck diff request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<DeckSyncResult> CompareDecksAsync(DeckDiffRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Why: the loader keeps Archidekt maybeboard cards for Convert, and full export uses LoadedDecks.
        var loadedDecks = new LoadedDecks(
            DeckEntryFilter.ExcludeMaybeboard(await LoadLeftEntriesAsync(request, cancellationToken).ConfigureAwait(false)),
            DeckEntryFilter.ExcludeMaybeboard(await LoadRightEntriesAsync(request, cancellationToken).ConfigureAwait(false)));

        var leftSystem = DeckSyncSupport.GetLeftPanelSystem(request.Direction);
        var rightSystem = DeckSyncSupport.GetRightPanelSystem(request.Direction);
        var leftIsSource = DeckSyncSupport.IsLeftPanelSource(request.Direction);
        var (sourceLabel, targetLabel) = DeckSyncSupport.GetResultLabels(
            leftIsSource ? leftSystem : rightSystem,
            leftIsSource ? rightSystem : leftSystem);
        _deckEntryLoader.ValidateCommanderDeckSize(leftIsSource ? sourceLabel : targetLabel, loadedDecks.MoxfieldEntries);
        _deckEntryLoader.ValidateCommanderDeckSize(leftIsSource ? targetLabel : sourceLabel, loadedDecks.ArchidektEntries);

        var sourceEntries = DeckSyncSupport.GetSourceEntries(request.Direction, loadedDecks)
            .Where(entry => !string.Equals(entry.Board, "sideboard", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var targetEntries = DeckSyncSupport.GetTargetEntries(request.Direction, loadedDecks)
            .Where(entry => !string.Equals(entry.Board, "sideboard", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var diff = new DiffEngine(request.Mode).Compare(sourceEntries, targetEntries);

        return new DeckSyncResult(diff, loadedDecks);
    }

    /// <summary>
    /// Loads Moxfield entries by parsing text or calling the API.
    /// </summary>
    /// <param name="request">Request containing inputs.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private Task<List<DeckEntry>> LoadLeftEntriesAsync(DeckDiffRequest request, CancellationToken cancellationToken)
    {
        var systemName = DeckSyncSupport.GetLeftPanelSystem(request.Direction);
        return _deckEntryLoader.LoadAsync(
            new DeckLoadRequest(
                GetPlatform(systemName),
                request.MoxfieldInputSource == DeckInputSource.PublicUrl ? DeckInputKind.PublicUrl : DeckInputKind.PastedText,
                request.MoxfieldInputSource == DeckInputSource.PublicUrl ? request.MoxfieldUrl ?? string.Empty : request.MoxfieldText ?? string.Empty,
                ExcludeMaybeboard: string.Equals(systemName, "Moxfield", StringComparison.OrdinalIgnoreCase)),
            cancellationToken);
    }

    /// <summary>
    /// Loads Archidekt entries either via API or text parsing.
    /// </summary>
    /// <param name="request">Request containing inputs.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private Task<List<DeckEntry>> LoadRightEntriesAsync(DeckDiffRequest request, CancellationToken cancellationToken)
    {
        var systemName = DeckSyncSupport.GetRightPanelSystem(request.Direction);
        return _deckEntryLoader.LoadAsync(
            new DeckLoadRequest(
                GetPlatform(systemName),
                request.ArchidektInputSource == DeckInputSource.PublicUrl ? DeckInputKind.PublicUrl : DeckInputKind.PastedText,
                request.ArchidektInputSource == DeckInputSource.PublicUrl ? request.ArchidektUrl ?? string.Empty : request.ArchidektText ?? string.Empty,
                ExcludeMaybeboard: string.Equals(systemName, "Moxfield", StringComparison.OrdinalIgnoreCase)),
            cancellationToken);
    }

    /// <summary>
    /// Maps a display system name to the shared deck platform enum.
    /// </summary>
    /// <param name="systemName">Display name from the compare workflow.</param>
    /// <returns>The corresponding deck platform.</returns>
    private static DeckPlatform GetPlatform(string systemName)
    {
        return string.Equals(systemName, "Archidekt", StringComparison.OrdinalIgnoreCase)
            ? DeckPlatform.Archidekt
            : DeckPlatform.Moxfield;
    }
}
