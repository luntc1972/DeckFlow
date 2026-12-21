namespace DeckFlow.Core.Analysis.Comparison;

/// <summary>
/// Builds the deck-comparison prompt packet by hydrating two decks side-by-side.
/// </summary>
public interface IDeckComparisonService
{
    /// <summary>
    /// Builds the deck-comparison packet for the supplied two-deck request.
    /// </summary>
    /// <param name="request">Comparison workflow request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<DeckComparisonResult> BuildAsync(DeckComparisonRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Attempts to compute the packet-session cache key for the supplied comparison request.
    /// </summary>
    /// <param name="request">Comparison workflow request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<string?> TryComputeCacheKeyAsync(DeckComparisonRequest request, CancellationToken cancellationToken);
}
