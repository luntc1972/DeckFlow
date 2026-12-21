using DeckFlow.Core.Models;

namespace DeckFlow.Core.Analysis.Primer;

/// <summary>
/// Builds deck-primer prompt packets for all enabled AI platforms.
/// </summary>
public interface IDeckPrimerPacketService
{
    /// <summary>
    /// Builds the primer packet outputs for the supplied request.
    /// </summary>
    /// <param name="request">Current deck-primer request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<DeckPrimerPacketResult> BuildAsync(DeckPrimerRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Attempts to compute the packet-session cache key for the supplied request.
    /// </summary>
    /// <param name="request">Current deck-primer request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<string?> TryComputeCacheKeyAsync(DeckPrimerRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Evaluates whether the current deck has drifted from the deck a primer was generated against.
    /// PURE and synchronous: performs no I/O and never fetches or rebuilds. The deck-only multiset hash
    /// is computed identically to the primer cache key's deck component so fresh/stale never disagrees
    /// with cache behavior (PRIMER-02). When the deck differs, the changed-card count is computed from
    /// the in-hand saved/current decks via a loose diff, excluding printing-only differences (PRIMER-04).
    /// </summary>
    /// <param name="generatedPrimerHash">Deck-only multiset hash captured when the primer was generated
    /// (browser hidden field or uploaded zip); null/empty resolves to fresh.</param>
    /// <param name="currentDeckEntries">The in-hand current deck entries; null/empty means no comparison is possible.</param>
    /// <param name="savedGenerationDeckEntries">The deck entries the primer was generated from, when
    /// available; null/empty suppresses the changed-card count.</param>
    /// <returns>Stale flag, optional changed-card count, and the current deck's multiset hash.</returns>
    PrimerStaleness EvaluateStaleness(
        string? generatedPrimerHash,
        IReadOnlyList<DeckEntry>? currentDeckEntries,
        IReadOnlyList<DeckEntry>? savedGenerationDeckEntries)
        => new(IsStale: false, ChangedCardCount: null, CurrentDeckHash: null);

    /// <summary>
    /// Parses pasted deck export text into entries using ONLY the local Moxfield/Archidekt text parsers.
    /// Network-free: an absolute Moxfield/Archidekt URL is rejected (returns null) rather than imported,
    /// so this primitive can never trigger an upstream call (PRIMER-03). Blank or unrecognized input
    /// returns null.
    /// </summary>
    /// <param name="deckExportText">Untrusted user paste text.</param>
    /// <returns>Parsed entries, or null when blank, a deck URL, or unrecognized.</returns>
    /// <exception cref="InvalidOperationException">A pasted quantity is out of range. The exception includes the user-facing range message.</exception>
    IReadOnlyList<DeckEntry>? TryParseDeckTextLocal(string? deckExportText) => null;
}
