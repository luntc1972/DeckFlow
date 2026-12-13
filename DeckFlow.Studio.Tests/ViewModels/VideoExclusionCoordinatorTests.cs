using DeckFlow.Core.Orchestration;
using DeckFlow.Studio.ViewModels;
using Xunit;

namespace DeckFlow.Studio.Tests.ViewModels;

public sealed class VideoExclusionCoordinatorTests : IDisposable
{
    private const string VideoId = "video-1";

    private readonly FakeSkippedVideoStore _skippedStore = new();
    private readonly FakeContentKbOrchestrator _maintenanceOrchestrator = new();
    private readonly HarvestSessionState _sessionState = new();
    private readonly VideoExclusionCoordinator _coordinator;

    public VideoExclusionCoordinatorTests()
    {
        _coordinator = new VideoExclusionCoordinator(_skippedStore, _maintenanceOrchestrator, _sessionState);
    }

    public void Dispose() => _sessionState.Dispose();

    [Fact]
    public async Task SkipVideoAsync_AddsSkipAndInvalidatesEligibility()
    {
        await _coordinator.SkipVideoAsync(VideoId);

        Assert.Equal(VideoId, Assert.Single(_skippedStore.AddCalls));
        Assert.Equal(1, _sessionState.Version);
    }

    [Fact]
    public async Task SkipVideoAsync_PropagatesStoreExceptionWithoutInvalidatingEligibility()
    {
        var expected = new InvalidOperationException("Skip add failed.");
        _skippedStore.ThrowOnAdd = expected;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => _coordinator.SkipVideoAsync(VideoId));

        Assert.Same(expected, exception);
        Assert.Equal(0, _sessionState.Version);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BlockVideoAsync_InvalidatesEligibilityOnlyOnSuccess(bool success)
    {
        var expected = new ContentMaintenanceResult { Success = success };
        _maintenanceOrchestrator.CannedMaintenanceResult = expected;

        var result = await _coordinator.BlockVideoAsync(VideoId);

        Assert.Equal(VideoId, Assert.Single(_maintenanceOrchestrator.BlockCalls));
        Assert.Same(expected, result);
        Assert.Equal(success ? 1 : 0, _sessionState.Version);
    }

    [Fact]
    public async Task BlockVideoAsync_PropagatesOrchestratorExceptionWithoutInvalidatingEligibility()
    {
        var expected = new InvalidOperationException("Block failed.");
        _maintenanceOrchestrator.ThrowOnBlock = expected;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => _coordinator.BlockVideoAsync(VideoId));

        Assert.Same(expected, exception);
        Assert.Equal(0, _sessionState.Version);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnskipVideoAsync_InvalidatesEligibilityOnlyWhenSkipIsRemoved(bool skipped)
    {
        if (skipped)
        {
            _skippedStore.Seed(VideoId);
        }

        var removed = await _coordinator.UnskipVideoAsync(VideoId);

        Assert.Equal(skipped, removed);
        Assert.Equal(skipped ? 1 : 0, _sessionState.Version);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnblockVideoAsync_InvalidatesEligibilityOnlyOnSuccess(bool success)
    {
        var expected = new ContentMaintenanceResult { Success = success };
        _maintenanceOrchestrator.CannedMaintenanceResult = expected;

        var result = await _coordinator.UnblockVideoAsync(VideoId);

        Assert.Same(expected, result);
        Assert.Equal(success ? 1 : 0, _sessionState.Version);
    }

    [Fact]
    public async Task UnskipVideoAsync_PropagatesStoreExceptionWithoutInvalidatingEligibility()
    {
        var expected = new InvalidOperationException("Skip removal failed.");
        _skippedStore.ThrowOnRemove = expected;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => _coordinator.UnskipVideoAsync(VideoId));

        Assert.Same(expected, exception);
        Assert.Equal(0, _sessionState.Version);
    }

    [Fact]
    public async Task UnblockVideoAsync_PropagatesOrchestratorExceptionWithoutInvalidatingEligibility()
    {
        var expected = new InvalidOperationException("Unblock failed.");
        _maintenanceOrchestrator.ThrowOnUnblock = expected;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => _coordinator.UnblockVideoAsync(VideoId));

        Assert.Same(expected, exception);
        Assert.Equal(0, _sessionState.Version);
    }
}
