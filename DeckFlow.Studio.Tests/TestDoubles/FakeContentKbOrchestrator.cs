using DeckFlow.Core.Content;
using DeckFlow.Core.Orchestration;

namespace DeckFlow.Studio.Tests;

/// <summary>
/// Minimal fake for <see cref="IContentKbOrchestrator"/>.
/// GetApprovedArtifactsAsync, CopyApprovedArtifactsToPrivateKbRootAsync, and the three
/// content maintenance methods are wired to canned returns; all other inherited interface
/// members throw NotImplementedException.
/// </summary>
internal sealed class FakeContentKbOrchestrator : IContentKbOrchestrator
{
    // ── Canned returns ──────────────────────────────────────────────────────
    public BlockedVideoListResult CannedBlockedResult { get; set; } = new();

    public ContentMaintenanceResult CannedMaintenanceResult { get; set; } = new() { Success = true };

    // ── Call recording ──────────────────────────────────────────────────────
    public int ApprovedRowReadCount { get; private set; }
    public Func<int, IReadOnlyList<ApprovedArtifact>>? ApprovedRowsOnRead { get; set; }

    public Task<IReadOnlyList<ApprovedArtifact>> GetApprovedArtifactsAsync(CancellationToken cancellationToken = default)
    {
        ApprovedRowReadCount++;
        if (ThrowOnApprovedRowRead is not null)
        {
            throw ThrowOnApprovedRowRead;
        }

        return Task.FromResult(ApprovedRowsOnRead?.Invoke(ApprovedRowReadCount) ?? []);
    }

    public List<IReadOnlyList<string>> CopyArtifactsCalls { get; } = new();
    public List<string> UnblockCalls { get; } = new();
    public List<string> BlockCalls { get; } = new();

    // ── Fault injection ─────────────────────────────────────────────────────
    public Exception? ThrowOnApprovedRowRead { get; set; }

    public Exception? ThrowOnCopy { get; set; }

    public Exception? ThrowOnBlock { get; set; }

    public Exception? ThrowOnUnblock { get; set; }

    public Action? OnCopyArtifacts { get; set; }

    // ── IApprovedArtifactPublisher (exercised by Publish.razor) ──────────────────
    public Task<IReadOnlyList<string>> CopyApprovedArtifactsToPrivateKbRootAsync(
        string dataRoot,
        string repoRoot,
        IReadOnlyList<string> artifactPaths,
        CancellationToken cancellationToken = default)
    {
        CopyArtifactsCalls.Add(artifactPaths);
        OnCopyArtifacts?.Invoke();
        if (ThrowOnCopy is not null)
        {
            throw ThrowOnCopy;
        }

        // Why: echo the requested paths so tests can assert the commit stages exactly the pushed
        // bodies (not a canned set) — the real orchestrator returns the copied paths verbatim.
        return Task.FromResult(artifactPaths);
    }

    // ── IHarvestOrchestrator ────────────────────────────────────────────────
    public Task<HarvestResult> HarvestAsync(
        int limit,
        IReadOnlyList<string>? videoIds = null,
        long? sourceId = null,
        IOrchestratorProgress? progress = null,
        CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    // ── IDistillOrchestrator ────────────────────────────────────────────────
    /// <inheritdoc />
    public Task<RedistillItemResult> RedistillItemAsync(
        string keyType,
        string key,
        bool isSubscriptionProvider,
        IOrchestratorProgress? progress = null,
        CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task<DistillResult> DistillAsync(
        int limit,
        bool dryRun,
        bool isSubscriptionProvider,
        bool redistill = false,
        IReadOnlyList<string>? videoIds = null,
        IOrchestratorProgress? progress = null,
        CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    // ── IContentMaintenanceOrchestrator ─────────────────────────────────────
    public Task<ContentMaintenanceResult> BlockVideoAsync(
        string youtubeVideoId,
        string? reason,
        IOrchestratorProgress? progress = null,
        CancellationToken cancellationToken = default)
    {
        BlockCalls.Add(youtubeVideoId);
        if (ThrowOnBlock is not null)
        {
            return Task.FromException<ContentMaintenanceResult>(ThrowOnBlock);
        }

        return Task.FromResult(CannedMaintenanceResult);
    }

    public Task<ContentMaintenanceResult> UnblockVideoAsync(
        string youtubeVideoId,
        IOrchestratorProgress? progress = null,
        CancellationToken cancellationToken = default)
    {
        UnblockCalls.Add(youtubeVideoId);
        if (ThrowOnUnblock is not null)
        {
            return Task.FromException<ContentMaintenanceResult>(ThrowOnUnblock);
        }

        return Task.FromResult(CannedMaintenanceResult);
    }

    public Task<ContentMaintenanceResult> ResetCorpusAsync(
        bool dryRun,
        IOrchestratorProgress? progress = null,
        CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task<BlockedVideoListResult> ListBlockedAsync(
        IOrchestratorProgress? progress = null,
        CancellationToken cancellationToken = default)
        => Task.FromResult(CannedBlockedResult);

    // ── IContentSourceManager ───────────────────────────────────────────────
    public Task<ContentSourceResult> AddSourceAsync(
        string url,
        string name,
        string type,
        IOrchestratorProgress? progress = null,
        CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task<ContentSourceResult> SetSourceEnabledAsync(
        long id,
        bool enabled,
        IOrchestratorProgress? progress = null,
        CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task<ContentSourceResult> EnsureYoutubeSourceAsync(
        string url,
        string name,
        IOrchestratorProgress? progress = null,
        CancellationToken cancellationToken = default)
        => throw new NotImplementedException();
}
