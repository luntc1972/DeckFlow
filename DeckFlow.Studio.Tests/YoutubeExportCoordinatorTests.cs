using System.Text;
using DeckFlow.Core.Integration;
using DeckFlow.Studio.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;

namespace DeckFlow.Studio.Tests;

public sealed class YoutubeExportCoordinatorTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task Export_BlankChannel_ReturnsMessageWithoutCall(string? channel)
    {
        var lister = new YoutubeExportTestLister();
        var result = await Create(lister).ExportAsync(channel);
        Assert.Equal("Enter a YouTube channel handle or URL.", result.Message);
        Assert.Equal(0, lister.Calls);
    }

    [Theory]
    [InlineData(null, "txt", "text/plain; charset=utf-8")]
    [InlineData("CSV", "csv", "text/csv; charset=utf-8")]
    public async Task Export_ValidChannel_ReturnsFile(string? format, string extension, string contentType)
    {
        var lister = new YoutubeExportTestLister();
        var result = await Create(lister).ExportAsync("@ExampleChannel", 10, format);
        Assert.Equal("examplechannel-videos." + extension, result.FileName);
        Assert.Equal(contentType, result.ContentType);
        var text = Encoding.UTF8.GetString(result.Content!);
        Assert.Contains("2026-02-25", text);
        if (extension == "csv")
        {
            Assert.StartsWith("video_id,title,views,uploaded_utc,url", text);
            Assert.Contains("69454", text);
        }
        else
        {
            Assert.Contains("Channel: @ExampleChannel", text);
            Assert.Contains("69,454", text);
            Assert.Contains("https://youtu.be/vid-1", text);
            Assert.Contains("Total listed: 1", text);
        }
        Assert.Equal(1, lister.Calls);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(100, 100)]
    [InlineData(999, 500)]
    public async Task Export_Limit_ClampsAndTrims(int limit, int expected)
    {
        var lister = new YoutubeExportTestLister();
        var result = await Create(lister).ExportAsync("  @!  ", limit);
        Assert.Equal(expected, lister.Limit);
        Assert.Equal("@!", lister.Channel);
        Assert.Equal("channel-videos.txt", result.FileName);
    }

    [Fact]
    public async Task Export_NoVideos_ReturnsMessage()
    {
        var lister = new YoutubeExportTestLister { Run = _ => Task.FromResult<IReadOnlyList<YouTubeChannelVideo>>([]) };
        Assert.Equal("No videos found for that channel.", (await Create(lister).ExportAsync("@empty")).Message);
    }

    [Fact]
    public async Task Export_ListerThrows_ReturnsMessage()
    {
        var lister = new YoutubeExportTestLister { Run = _ => throw new InvalidOperationException("channel not found") };
        var logger = new ViewModels.CreatorProfileCoordinatorTests.LevelLogger<YoutubeExportCoordinator>();
        Assert.Equal("YouTube lookup failed: channel not found", (await new YoutubeExportCoordinator(lister, logger).ExportAsync("@broken")).Message);
        Assert.Equal([Microsoft.Extensions.Logging.LogLevel.Error], logger.Levels);
        Assert.Equal(["YouTube export failed for channel input."], logger.Templates);
    }

    [Fact]
    public async Task Export_ListerCancels_ReturnsTimeoutMessage()
    {
        var lister = new YoutubeExportTestLister { Run = _ => throw new OperationCanceledException() };
        Assert.Equal("YouTube lookup timed out — try a smaller video count.", (await Create(lister).ExportAsync("@slow")).Message);
    }

    [Fact]
    public async Task Export_PageCanceled_PropagatesCancellation()
    {
        using var source = new CancellationTokenSource();
        var lister = new YoutubeExportTestLister { Run = token => { source.Cancel(); token.ThrowIfCancellationRequested(); throw new InvalidOperationException(); } };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create(lister).ExportAsync("@slow", cancellationToken: source.Token));
    }

    [Fact]
    public async Task Export_CanceledAfterListerReturns_PropagatesCancellation()
    {
        using var source = new CancellationTokenSource();
        var lister = new YoutubeExportTestLister
        {
            Run = _ =>
            {
                source.Cancel();
                return Task.FromResult<IReadOnlyList<YouTubeChannelVideo>>([]);
            },
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create(lister).ExportAsync("@example", cancellationToken: source.Token));
    }

    private static YoutubeExportCoordinator Create(YoutubeExportTestLister lister) =>
        new(lister, NullLogger<YoutubeExportCoordinator>.Instance);
}

internal sealed class YoutubeExportTestLister : IYouTubeChannelVideoLister
{
    public int Calls { get; private set; }
    public int Limit { get; private set; }
    public string? Channel { get; private set; }
    public Func<CancellationToken, Task<IReadOnlyList<YouTubeChannelVideo>>> Run { get; init; } =
        _ => Task.FromResult<IReadOnlyList<YouTubeChannelVideo>>([new()
        {
            VideoId = "vid-1",
            Title = "Example video",
            Url = "https://youtu.be/vid-1",
            ViewCount = 69454,
            PublishedUtc = new DateTimeOffset(2026, 2, 25, 0, 0, 0, TimeSpan.Zero),
        }]);

    public Task<IReadOnlyList<YouTubeChannelVideo>> ListRecentAsync(string channelUrl, int limit, int skip = 0, CancellationToken ct = default)
    {
        Calls++;
        Limit = limit;
        Channel = channelUrl;
        return Run(ct);
    }

    public Task<IReadOnlyList<YouTubeChannelVideo>> GetByIdsAsync(IReadOnlyList<string> videoIds, CancellationToken ct = default) =>
        throw new NotSupportedException();
}
