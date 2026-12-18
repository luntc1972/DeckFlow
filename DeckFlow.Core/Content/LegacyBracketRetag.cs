using System.Text.Json;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Orchestration;

namespace DeckFlow.Core.Content;

/// <summary>Previews legacy bracket tags and re-distills the items from a saved preview.</summary>
/// <param name="videoStore">The content video store.</param>
/// <param name="distillOrchestrator">The targeted distillation orchestrator.</param>
public sealed class LegacyBracketRetag(IContentVideoStore videoStore, IDistillOrchestrator distillOrchestrator)
{
    private const int FormatVersion = 1;
    private static readonly JsonSerializerOptions ReportJsonOptions = new() { WriteIndented = true };

    /// <summary>Writes a preview of the selected items without changing stored content.</summary>
    /// <param name="reportPath">The path to write the JSON preview.</param>
    /// <param name="publishedArtifactRoot">Optional directory to scan for unmatched legacy-tagged artifacts.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The saved preview report.</returns>
    public async Task<LegacyBracketRetagPreviewReport> PreviewAsync(
        string reportPath,
        string? publishedArtifactRoot = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reportPath);
        var taggedItems = await videoStore.ListLegacyBracketTaggedItemsAsync(cancellationToken).ConfigureAwait(false);
        var items = taggedItems.Select(item => new LegacyBracketRetagPreviewItem(
            item.KeyType,
            item.Key,
            item.BracketTags,
            item.LatestTranscriptBody is { } transcript ? DistillationValidation.ComputeProjectedVideoCostUsd(transcript) : 0m,
            item.LatestTranscriptBody is not null)).ToArray();

        var tagCounts = items.SelectMany(item => item.BracketTags.Distinct(StringComparer.OrdinalIgnoreCase))
            .GroupBy(tag => tag, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
        int? gapCount = publishedArtifactRoot is null
            ? null
            : await CountPublishedFileGapsAsync(publishedArtifactRoot, items, cancellationToken).ConfigureAwait(false);
        var report = new LegacyBracketRetagPreviewReport(
            FormatVersion, DateTimeOffset.UtcNow, items, tagCounts, items.Sum(item => item.ProjectedCostUsd), gapCount);
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, ReportJsonOptions), cancellationToken).ConfigureAwait(false);
        return report;
    }

    /// <summary>Re-distills the exact items in a saved preview and writes the outcomes.</summary>
    /// <param name="previewPath">The path to the reviewed JSON preview.</param>
    /// <param name="reportPath">The path to write the JSON apply report.</param>
    /// <param name="isSubscriptionProvider">Whether the LLM provider is subscription-backed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The saved apply report, including any refusal.</returns>
    public async Task<LegacyBracketRetagApplyReport> ApplyAsync(
        string previewPath,
        string reportPath,
        bool isSubscriptionProvider,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(previewPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(reportPath);

        var outcomes = new List<RedistillItemResult>();
        try
        {
            string? refusal = null;
            if (!isSubscriptionProvider)
            {
                refusal = "The classifier requires a subscription LLM provider.";
            }
            else
            {
                var preview = await ReadPreviewAsync(previewPath, cancellationToken).ConfigureAwait(false);
                // Why: Validate the whole selection before calling the orchestrator for any item.
                if (preview is null || preview.FormatVersion != FormatVersion || preview.Items is not { Count: > 0 }
                    || preview.Items.Any(item => item is null || string.IsNullOrWhiteSpace(item.Key)
                        || item.KeyType is not (ContentSourceType.Youtube or ContentSourceType.Podcast)))
                {
                    refusal = "A readable preview with a supported format version and a nonempty list of valid keys is required.";
                }
                else if (preview.Items.Select(item => (item.KeyType, item.Key)).Distinct().Count() != preview.Items.Count)
                {
                    refusal = "The preview contains a duplicate typed key.";
                }
                else
                {
                    // Why: A report destination failure must stop apply before it changes any items.
                    var initialReport = new LegacyBracketRetagApplyReport(FormatVersion, DateTimeOffset.UtcNow, outcomes, RefusalReason: null);
                    try
                    {
                        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(initialReport, ReportJsonOptions), cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        throw new RetagReportDestinationException(reportPath, exception);
                    }
                    foreach (var item in preview.Items)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            outcomes.Add(await distillOrchestrator.RedistillItemAsync(
                                item.KeyType, item.Key, isSubscriptionProvider, cancellationToken: cancellationToken).ConfigureAwait(false));
                        }
                        catch (Exception exception) when (exception is not OperationCanceledException)
                        {
                            // Why: The reviewed list can contain independent failures; keep processing it in order.
                            outcomes.Add(new RedistillItemResult(item.KeyType, item.Key, RedistillItemResult.Failed, exception.Message));
                        }
                    }
                }
            }

            var report = new LegacyBracketRetagApplyReport(FormatVersion, DateTimeOffset.UtcNow, outcomes, refusal);
            await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, ReportJsonOptions), cancellationToken).ConfigureAwait(false);
            return report;
        }
        catch (OperationCanceledException)
        {
            var report = new LegacyBracketRetagApplyReport(FormatVersion, DateTimeOffset.UtcNow, outcomes, RefusalReason: null, Cancelled: true);
            await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, ReportJsonOptions), CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<LegacyBracketRetagPreviewReport?> ReadPreviewAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = File.OpenRead(path);
            return await JsonSerializer.DeserializeAsync<LegacyBracketRetagPreviewReport>(
                stream, ReportJsonOptions, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <remarks>
    /// Current artifact front matter stores only <c>video_id</c> and <c>url</c> for identity.
    /// The scan infers the key type from the URL host when no typed identifier is present.
    /// </remarks>
    private static async Task<int> CountPublishedFileGapsAsync(
        string root,
        IReadOnlyList<LegacyBracketRetagPreviewItem> items,
        CancellationToken cancellationToken)
    {
        var selectedKeys = items.Select(item => (item.KeyType, item.Key)).ToHashSet();
        var count = 0;
        foreach (var path in Directory.EnumerateFiles(root, "*.md", SearchOption.AllDirectories))
        {
            var raw = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            var (header, _) = ContentArtifactParser.SplitHeader(raw);
            try
            {
                var tags = ContentArtifactSpec.DeserializeTags(header.GetValueOrDefault("bracket"));
                if (HasLegacyBracketTag(tags) && !selectedKeys.Contains(GetArtifactKey(header)))
                {
                    count++;
                }
            }
            catch (JsonException)
            {
                // Why: Only parseable artifact metadata can establish a legacy bracket tag.
            }
        }

        return count;
    }

    private static (string KeyType, string Key) GetArtifactKey(IReadOnlyDictionary<string, string> header)
    {
        var youtubeId = ReadHeaderValue(header, "youtube_video_id");
        if (!string.IsNullOrWhiteSpace(youtubeId))
        {
            return (ContentSourceType.Youtube, youtubeId);
        }

        var rssGuid = ReadHeaderValue(header, "rss_guid");
        if (!string.IsNullOrWhiteSpace(rssGuid))
        {
            return (ContentSourceType.Podcast, rssGuid);
        }

        // Why: The current writer uses video_id for both key types; its URL identifies YouTube artifacts.
        var key = ReadHeaderValue(header, "video_id") ?? string.Empty;
        var url = ReadHeaderValue(header, "url");
        var isYoutube = Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase));
        return (isYoutube ? ContentSourceType.Youtube : ContentSourceType.Podcast, key);
    }

    private static string? ReadHeaderValue(IReadOnlyDictionary<string, string> header, string name)
    {
        var value = header.GetValueOrDefault(name);
        return value?.StartsWith('"') == true ? JsonSerializer.Deserialize<string>(value) : value;
    }

    private static bool HasLegacyBracketTag(IReadOnlyList<string> tags)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        return tags.Contains("Core", comparer) || tags.Contains("Upgraded", comparer) || tags.Contains("Optimized", comparer)
            || (tags.Contains("cEDH", comparer) && !tags.Contains("Unlimited", comparer));
    }
}

/// <summary>Indicates that the database lacks tables required for a retag preview.</summary>
/// <param name="missingTables">The tables required by the preview query that are absent.</param>
public sealed class MissingContentSchemaException(IReadOnlyList<string> missingTables)
    : InvalidOperationException(
        $"The database is missing the content schema tables: {string.Join(", ", missingTables)}. Initialize the Content KB schema before previewing.");

/// <summary>Indicates that the apply report could not be written before retagging.</summary>
/// <param name="path">The apply report destination.</param>
/// <param name="innerException">The error that prevented the initial report write.</param>
public sealed class RetagReportDestinationException(string path, Exception innerException)
    : IOException($"Cannot write the apply report at '{path}': {innerException.Message}", innerException);
