using Bunit;
using DeckFlow.Core.Integration;
using DeckFlow.Studio.Pages;
using DeckFlow.Studio.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using DeckFlow.Studio.Tests.ViewModels;
using Microsoft.AspNetCore.Components;

namespace DeckFlow.Studio.Tests;

public sealed class YoutubeExportPageTests : BunitContext
{
    [Fact]
    public void Export_ValidForm_InvokesDownload()
    {
        Register(new YoutubeExportTestLister());
        var page = Render<YoutubeExport>();
        Assert.Equal("100", page.Find("#video-count").GetAttribute("value"));
        page.Find("#channel").Change("@example");
        page.Find("form").Submit();
        page.WaitForAssertion(() =>
        {
            var invocation = Assert.Single(JSInterop.Invocations["studioDownload.fromStream"]);
            Assert.Equal("example-videos.txt", invocation.Arguments[0]);
            Assert.Equal("text/plain; charset=utf-8", invocation.Arguments[1]);
            Assert.False(page.Find("button").HasAttribute("disabled"));
        });
    }

    [Fact]
    public void Export_BlankChannel_ShowsMessage()
    {
        Register(new YoutubeExportTestLister());
        var page = Render<YoutubeExport>();
        page.Find("form").Submit();
        page.WaitForAssertion(() => Assert.Contains("Enter a YouTube channel handle or URL.", page.Markup));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Export_Pending_RestoresButtonAfterCompletion(bool fails)
    {
        var pending = new TaskCompletionSource<IReadOnlyList<YouTubeChannelVideo>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Register(new YoutubeExportTestLister { Run = _ => pending.Task });
        var page = Render<YoutubeExport>();
        page.Find("#channel").Change("@example");
        var submit = page.Find("form").TriggerEventAsync("onsubmit", EventArgs.Empty);
        page.WaitForAssertion(() =>
        {
            Assert.True(page.Find("button").HasAttribute("disabled"));
            Assert.Equal("Fetching from YouTube… this can take a minute", page.Find("button").TextContent);
        });
        if (fails)
        {
            pending.SetException(new InvalidOperationException("channel not found"));
        }
        else
        {
            pending.SetResult([new() { VideoId = "vid-1", Url = "https://youtu.be/vid-1", Title = "Example" }]);
        }

        await submit;
        page.WaitForAssertion(() =>
        {
            Assert.False(page.Find("button").HasAttribute("disabled"));
            Assert.Equal("Download list", page.Find("button").TextContent);
            if (fails)
            {
                Assert.Contains("YouTube lookup failed: channel not found", page.Markup);
            }
            else
            {
                Assert.Single(JSInterop.Invocations["studioDownload.fromStream"]);
            }
        });
    }

    [Fact]
    public async Task Export_PageCanceled_LogsWarningNotError()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var logger = new CreatorProfileCoordinatorTests.LevelLogger<YoutubeExport>();
        Services.AddSingleton<ILogger<YoutubeExport>>(logger);
        Register(new YoutubeExportTestLister
        {
            Run = async token =>
            {
                started.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return [];
            },
        });
        var page = Render<YoutubeExport>();
        page.Find("#channel").Change("@example");
        var submit = page.Find("form").TriggerEventAsync("onsubmit", EventArgs.Empty);
        await started.Task;
        await page.InvokeAsync(() => page.Instance.Dispose());
        await submit;
        Assert.Contains(LogLevel.Warning, logger.Levels);
        Assert.DoesNotContain(LogLevel.Error, logger.Levels);
        Assert.Empty(page.FindAll(".alert-danger"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Export_DownloadFailure_ShowsDownloadNotice(bool invalidOperation)
    {
        var logger = new CreatorProfileCoordinatorTests.LevelLogger<YoutubeExport>();
        Services.AddSingleton<ILogger<YoutubeExport>>(logger);
        Register(new YoutubeExportTestLister());
        Exception exception = invalidOperation ? new InvalidOperationException("download failed") : new Microsoft.JSInterop.JSException("download failed");
        JSInterop.SetupVoid("studioDownload.fromStream", _ => true).SetException(exception);
        var page = Render<YoutubeExport>();
        page.Find("#channel").Change("@example");
        page.Find("form").Submit();
        page.WaitForAssertion(() =>
        {
            Assert.Contains("The export was built but the download failed. Try again.", page.Markup);
            Assert.DoesNotContain("YouTube lookup failed", page.Markup);
            Assert.Equal(LogLevel.Warning, Assert.Single(logger.Levels));
            Assert.Equal("YouTube export download failed.", Assert.Single(logger.Templates));
        });
    }

    [Fact]
    public void Export_DownloadDisconnected_PreservesMessageAndLogsWarning()
    {
        var logger = new CreatorProfileCoordinatorTests.LevelLogger<YoutubeExport>();
        Services.AddSingleton<ILogger<YoutubeExport>>(logger);
        Register(new YoutubeExportTestLister());
        JSInterop.SetupVoid("studioDownload.fromStream", _ => true).SetException(new Microsoft.JSInterop.JSDisconnectedException("disconnected"));
        var page = Render<YoutubeExport>();
        page.Find("#channel").Change("@example");
        page.Find("form").Submit();
        page.WaitForAssertion(() =>
        {
            Assert.DoesNotContain("YouTube lookup failed", page.Markup);
            Assert.DoesNotContain("The export was built but the download failed", page.Markup);
            Assert.Equal(LogLevel.Warning, Assert.Single(logger.Levels));
            Assert.Equal("YouTube export download disconnected.", Assert.Single(logger.Templates));
        });
    }

    private void Register(YoutubeExportTestLister lister)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IYouTubeChannelVideoLister>(lister);
        Services.AddScoped<YoutubeExportCoordinator>();
    }
}
