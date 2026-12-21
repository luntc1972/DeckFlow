using DeckFlow.Core.Models;

namespace DeckFlow.Core.Diffing;

/// <summary>
/// Defines the deck synchronization service shared by the web UI and CLI.
/// </summary>
public interface IDeckSyncService
{
    /// <summary>
    /// Compares two decks according to the provided request.
    /// </summary>
    /// <param name="request">Deck diff request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<DeckSyncResult> CompareDecksAsync(DeckDiffRequest request, CancellationToken cancellationToken);
}
