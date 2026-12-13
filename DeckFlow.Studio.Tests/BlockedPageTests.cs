using Bunit;
using DeckFlow.Core.Content;
using DeckFlow.Core.Orchestration;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace DeckFlow.Studio.Tests;

/// <summary>
/// bUnit behavioral tests for Blocked.razor (REM-02: list + unblock + empty state).
/// </summary>
public sealed class BlockedPageTests : BunitContext
{
    private static readonly TimeSpan UnblockTimeout = TimeSpan.FromSeconds(5);

    public BlockedPageTests()
    {
        Services.AddHarvestSessionState();
        Services.AddSingleton<ISkippedVideoStore, FakeSkippedVideoStore>();
    }

    private IRenderedComponent<Blocked> RenderBlocked(
        IEnumerable<BlockedVideoListResult.BlockedVideoListItem> blocked)
    {
        var fake = new FakeContentKbOrchestrator
        {
            CannedBlockedResult = new BlockedVideoListResult { Items = blocked.ToList() },
        };
        Services.AddSingleton<IContentMaintenanceOrchestrator>(fake);
        return Render<Blocked>();
    }

    private (IRenderedComponent<Blocked> Cut, FakeContentKbOrchestrator Fake) RenderBlockedWithFake(
        IEnumerable<BlockedVideoListResult.BlockedVideoListItem> blocked)
    {
        var fake = new FakeContentKbOrchestrator
        {
            CannedBlockedResult = new BlockedVideoListResult { Items = blocked.ToList() },
        };
        Services.AddSingleton<IContentMaintenanceOrchestrator>(fake);
        var cut = Render<Blocked>();
        return (cut, fake);
    }

    [Fact]
    public void BlockedPage_NoBlockedVideos_ShowsEmptyState()
    {
        var cut = RenderBlocked(Array.Empty<BlockedVideoListResult.BlockedVideoListItem>());

        cut.WaitForAssertion(() => Assert.Contains("No blocked videos", cut.Markup));
    }

    [Fact]
    public void BlockedPage_WithBlockedVideos_ShowsTable()
    {
        var videos = new[]
        {
            new BlockedVideoListResult.BlockedVideoListItem
            {
                YoutubeVideoId = "abc123",
                BlockedUtc = DateTimeOffset.UtcNow,
                Reason = "spam",
            },
        };

        var cut = RenderBlocked(videos);

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("abc123", cut.Markup);
            Assert.Contains("Unblock Video", cut.Markup);
        });
    }

    [Fact]
    public async Task BlockedPage_Unblock_RemovesRowAndInvalidatesPendingEligibility()
    {
        var videos = new[]
        {
            new BlockedVideoListResult.BlockedVideoListItem
            {
                YoutubeVideoId = "abc123",
                BlockedUtc = DateTimeOffset.UtcNow,
                Reason = "spam",
            },
        };

        var (cut, fake) = RenderBlockedWithFake(videos);
        var state = Services.GetRequiredService<HarvestSessionState>();
        var initialVersion = state.Version;

        // Why: default 1s timeout flaked when Web+Core suites ran concurrently in a full-solution test run.
        cut.WaitForAssertion(() => Assert.Contains("abc123", cut.Markup), UnblockTimeout);

        cut.WaitForAssertion(() => Assert.False(cut.Find("button[aria-label='Unblock abc123']").HasAttribute("disabled")), UnblockTimeout);

        await cut.ClickAsync("button[aria-label='Unblock abc123']");

        cut.WaitForAssertion(
            () =>
            {
                Assert.Contains("abc123", fake.UnblockCalls);
                state.AssertEligibilityBumped(initialVersion);
                Assert.DoesNotContain("abc123", cut.Markup);
            },
            UnblockTimeout);
    }

    [Fact]
    public async Task BlockedPage_UnblockResultFailure_KeepsRowAndPendingEligibilityVersion()
    {
        var videos = new[]
        {
            new BlockedVideoListResult.BlockedVideoListItem
            {
                YoutubeVideoId = "abc123",
                BlockedUtc = DateTimeOffset.UtcNow,
                Reason = "spam",
            },
        };
        const string safeFailureMessage = "Unblock failed. Try again.";
        const string rawDbPath = @"C:\data\deckflow.sqlite";

        var fake = new FakeContentKbOrchestrator
        {
            CannedBlockedResult = new BlockedVideoListResult { Items = videos.ToList() },
            CannedMaintenanceResult = new ContentMaintenanceResult
            {
                Success = false,
                Message = safeFailureMessage,
            },
        };
        Services.AddSingleton<IContentMaintenanceOrchestrator>(fake);

        var cut = Render<Blocked>();
        var state = Services.GetRequiredService<HarvestSessionState>();
        var initialVersion = state.Version;

        cut.WaitForAssertion(() => Assert.Contains("abc123", cut.Markup), UnblockTimeout);

        cut.WaitForAssertion(() => Assert.False(cut.Find("button[aria-label='Unblock abc123']").HasAttribute("disabled")), UnblockTimeout);

        await cut.ClickAsync("button[aria-label='Unblock abc123']");

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("abc123", fake.UnblockCalls);
            Assert.Contains("abc123", cut.Markup);
            Assert.Contains(safeFailureMessage, cut.Markup);
            Assert.DoesNotContain(rawDbPath, cut.Markup);
            Assert.Equal(initialVersion, state.Version);
        }, UnblockTimeout);
    }
}
