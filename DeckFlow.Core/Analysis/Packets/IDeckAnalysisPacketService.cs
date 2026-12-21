namespace DeckFlow.Core.Analysis.Packets;

/// <summary>
/// Builds analysis and set-upgrade prompt packets for the deck-analysis page.
/// </summary>
public interface IDeckAnalysisPacketService
{
    /// <summary>
    /// Builds the next packet outputs for the supplied workflow state.
    /// </summary>
    /// <param name="request">Current workflow request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<DeckAnalysisPacketResult> BuildAsync(DeckAnalysisRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Attempts to compute the packet-session cache key for the supplied request.
    /// </summary>
    /// <param name="request">Current workflow request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<string?> TryComputeCacheKeyAsync(DeckAnalysisRequest request, CancellationToken cancellationToken);
}
