using DeckFlow.Core.Content;
using DeckFlow.Core.Orchestration;

namespace DeckFlow.Studio.ViewModels;

/// <summary>
/// Adds and removes video exclusions and invalidates cached Harvest eligibility for the current circuit.
/// </summary>
public sealed class VideoExclusionCoordinator
{
    private readonly ISkippedVideoStore _skippedVideoStore;
    private readonly IContentMaintenanceOrchestrator _maintenanceOrchestrator;
    private readonly HarvestSessionState _sessionState;

    /// <summary>
    /// Creates a coordinator that invalidates the circuit's Harvest state when exclusions change.
    /// </summary>
    public VideoExclusionCoordinator(
        ISkippedVideoStore skippedVideoStore,
        IContentMaintenanceOrchestrator maintenanceOrchestrator,
        HarvestSessionState sessionState)
    {
        _skippedVideoStore = skippedVideoStore;
        _maintenanceOrchestrator = maintenanceOrchestrator;
        _sessionState = sessionState;
    }

    /// <summary>
    /// Adds a skip and invalidates Harvest eligibility after the store operation completes.
    /// </summary>
    public async Task SkipVideoAsync(
        string videoId,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        await _skippedVideoStore.AddSkipAsync(videoId, reason, cancellationToken);
        _sessionState.NotifyExclusionsChanged();
    }

    /// <summary>
    /// Adds a block and invalidates Harvest eligibility when the operation succeeds.
    /// </summary>
    public async Task<ContentMaintenanceResult> BlockVideoAsync(
        string videoId,
        IOrchestratorProgress? progress = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _maintenanceOrchestrator.BlockVideoAsync(videoId, reason: null, progress, cancellationToken);
        if (result.Success)
        {
            _sessionState.NotifyExclusionsChanged();
        }

        return result;
    }

    /// <summary>
    /// Removes a skip and invalidates Harvest eligibility if the skip existed.
    /// </summary>
    public async Task<bool> UnskipVideoAsync(string videoId, CancellationToken cancellationToken = default)
    {
        var removed = await _skippedVideoStore.RemoveSkipAsync(videoId, cancellationToken);
        if (removed)
        {
            _sessionState.NotifyExclusionsChanged();
        }

        return removed;
    }

    /// <summary>
    /// Removes a block and invalidates Harvest eligibility when the operation succeeds.
    /// </summary>
    public async Task<ContentMaintenanceResult> UnblockVideoAsync(
        string videoId,
        IOrchestratorProgress? progress = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _maintenanceOrchestrator.UnblockVideoAsync(videoId, progress, cancellationToken);
        if (result.Success)
        {
            _sessionState.NotifyExclusionsChanged();
        }

        return result;
    }
}
