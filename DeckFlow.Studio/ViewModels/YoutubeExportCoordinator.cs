using System.Text;
using DeckFlow.Core.Integration;

namespace DeckFlow.Studio.ViewModels;

/// <summary>Builds a bounded YouTube channel upload export.</summary>
public sealed class YoutubeExportCoordinator(IYouTubeChannelVideoLister lister, ILogger<YoutubeExportCoordinator> logger)
{
    /// <summary>Lists recent uploads and builds the selected file format.</summary>
    public async Task<YoutubeExportResult> ExportAsync(string? channel, int limit = 100, string? format = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(channel))
        {
            return new(Message: "Enter a YouTube channel handle or URL.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        try
        {
            var videos = await lister.ListRecentAsync(channel.Trim(), Math.Clamp(limit, 1, 500), ct: timeout.Token);
            cancellationToken.ThrowIfCancellationRequested();
            if (videos.Count == 0)
            {
                return new(Message: "No videos found for that channel.");
            }

            var csv = string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase);
            var content = csv
                ? YouTubeVideoListExport.BuildCsv(videos)
                : YouTubeVideoListExport.BuildText(channel, videos, DateTimeOffset.UtcNow);
            // Why: preserve existing download filenames rather than applying source-name slug rules.
            var slug = new string(channel.Select(character => char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : '-').ToArray()).Trim('-');
            if (slug.Length == 0)
            {
                slug = "channel";
            }

            return new($"{slug}-videos.{(csv ? "csv" : "txt")}", csv ? "text/csv; charset=utf-8" : "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(content));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(Message: "YouTube lookup timed out — try a smaller video count.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "YouTube export failed for channel input.");
            return new(Message: "YouTube lookup failed: " + exception.Message);
        }
    }
}
