using Bunit;
using DeckFlow.Core.Content;
using DeckFlow.Core.Orchestration;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Studio.Tests;

/// <summary>
/// bUnit behavioral tests for Skipped.razor (HSEL-03: list skipped videos + un-skip + empty state).
/// </summary>
public sealed class SkippedPageTests : BunitContext
{
    public SkippedPageTests()
    {
        Services.AddHarvestSessionState();
        Services.AddSingleton<IContentMaintenanceOrchestrator, FakeContentKbOrchestrator>();
    }

    private IRenderedComponent<Skipped> RenderPage(FakeSkippedVideoStore store)
    {
        Services.AddSingleton<ISkippedVideoStore>(store);
        return Render<Skipped>();
    }

    [Fact]
    public void Skipped_NoSkipped_ShowsEmptyState()
    {
        var cut = RenderPage(new FakeSkippedVideoStore());

        cut.WaitForAssertion(() => Assert.Contains("No skipped videos", cut.Markup));
    }

    [Fact]
    public void Skipped_WithSkipped_RendersRows()
    {
        var store = new FakeSkippedVideoStore();
        store.Seed("vid-1");

        var cut = RenderPage(store);

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("vid-1", cut.Markup);
            Assert.Contains("Un-skip", cut.Markup);
        });
    }

    [Fact]
    public async Task Skipped_Unskip_RemovesRowAndInvalidatesPendingEligibility()
    {
        var store = new FakeSkippedVideoStore();
        store.Seed("vid-1");
        var cut = RenderPage(store);

        var state = Services.GetRequiredService<HarvestSessionState>();
        var initialVersion = state.Version;
        cut.WaitForAssertion(() => Assert.Contains("vid-1", cut.Markup));
        await cut.ClickAsync("button[aria-label='Un-skip vid-1']");

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("vid-1", store.RemoveCalls);
            Assert.Contains("No skipped videos", cut.Markup);
            state.AssertEligibilityBumped(initialVersion);
        });
    }

    [Fact]
    public async Task Skipped_UnskipFailure_KeepsPendingEligibilityVersion()
    {
        var store = new FakeSkippedVideoStore();
        store.Seed("vid-1");
        var cut = RenderPage(store);
        var state = Services.GetRequiredService<HarvestSessionState>();
        var initialVersion = state.Version;

        cut.WaitForAssertion(() => Assert.Contains("vid-1", cut.Markup));
        // Why: model a row removed elsewhere after this page loaded, so the next remove returns false.
        Assert.True(await store.RemoveSkipAsync("vid-1"));
        store.RemoveCalls.Clear();
        await cut.ClickAsync("button[aria-label='Un-skip vid-1']");

        cut.WaitForAssertion(() =>
        {
            Assert.Equal("vid-1", Assert.Single(store.RemoveCalls));
            cut.Find("button[aria-label='Un-skip vid-1']");
            Assert.Contains("Un-skip failed. Try again.", cut.Markup);
            Assert.Equal(initialVersion, state.Version);
        });
    }
}
