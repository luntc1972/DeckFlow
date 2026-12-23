using Dapper;
using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DeckFlow.Core.Tests;

/// <summary>Tests targeted re-distillation storage against a temporary SQLite database.</summary>
public sealed class ContentVideoStoreRedistillTests : IDisposable
{
    private readonly string _dbPath;
    private readonly ContentSourceStore _sourceStore;
    private readonly ContentVideoStore _store;

    /// <summary>Creates stores that share a temporary database path.</summary>
    public ContentVideoStoreRedistillTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"content-video-redistill-test-{Guid.NewGuid():N}.db");
        _sourceStore = new ContentSourceStore(_dbPath);
        _store = new ContentVideoStore(_dbPath);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        using var connection = new SqliteConnection($"Data Source={Path.GetFullPath(_dbPath)}");
        SqliteConnection.ClearPool(connection);
        File.Delete(_dbPath);
    }

    [Theory]
    [InlineData("Optimized", "distilled", true)]
    [InlineData("Core", "filtered", false)]
    [InlineData("Upgraded", null, true)]
    [InlineData("cEDH", null, true)]
    [InlineData("optimized", null, true)]
    public async Task ListLegacyBracketTaggedItemsAsync_LegacyTag_ReturnsItemWithStoredCasing(
        string tag, string? status, bool sourceEnabled)
    {
        var sourceId = await InsertSourceAsync(ContentSourceType.Youtube);
        if (!sourceEnabled)
        {
            await _sourceStore.SetEnabledAsync(sourceId, false);
        }

        var videoId = await InsertVideoAsync(sourceId, "legacy-video");
        if (status is not null)
        {
            await _store.SetDistillStatusAsync(videoId, status);
        }

        await _store.InsertTagAsync(videoId, ContentTagDimension.Bracket, tag);
        await _store.InsertTagAsync(videoId, ContentTagDimension.Archetype, "Aggro");

        var item = Assert.Single(await _store.ListLegacyBracketTaggedItemsAsync());

        Assert.Equal(ContentSourceType.Youtube, item.KeyType);
        Assert.Equal("legacy-video", item.Key);
        Assert.Equal(tag, Assert.Single(item.BracketTags));
    }

    [Theory]
    [InlineData("cEDH", "Unlimited")]
    [InlineData("cEDH", "unlimited")]
    [InlineData("High-Power", null)]
    public async Task ListLegacyBracketTaggedItemsAsync_CurrentTags_ExcludesItem(string tag, string? secondTag)
    {
        var sourceId = await InsertSourceAsync(ContentSourceType.Youtube);
        var videoId = await InsertVideoAsync(sourceId, "current-video");
        await _store.InsertTagAsync(videoId, ContentTagDimension.Bracket, tag);
        if (secondTag is not null)
        {
            await _store.InsertTagAsync(videoId, ContentTagDimension.Bracket, secondTag);
        }

        await _store.InsertTagAsync(videoId, ContentTagDimension.Archetype, "Optimized");

        Assert.Empty(await _store.ListLegacyBracketTaggedItemsAsync());
    }

    [Fact]
    public async Task GetVideoByNaturalKeyAsync_SharedKeyAcrossTypes_ReturnsMatchingVideo()
    {
        const string sharedKey = "shared-key";
        var youtubeSourceId = await InsertSourceAsync(ContentSourceType.Youtube);
        var youtubeId = await InsertVideoAsync(youtubeSourceId, sharedKey);
        var podcastSourceId = await InsertSourceAsync(ContentSourceType.Podcast);
        var podcastId = await InsertVideoAsync(podcastSourceId, null, sharedKey);
        var otherId = await InsertVideoAsync(youtubeSourceId, "Z");
        await _sourceStore.SetEnabledAsync(podcastSourceId, false);
        await _store.SetDistillStatusAsync(podcastId, "filtered");
        await _store.InsertTagAsync(youtubeId, ContentTagDimension.Bracket, "Core");
        await _store.InsertTagAsync(youtubeId, ContentTagDimension.Bracket, "cEDH");
        await _store.InsertTagAsync(youtubeId, ContentTagDimension.Bracket, "Unlimited");
        await _store.InsertTagAsync(podcastId, ContentTagDimension.Bracket, "Upgraded");
        await _store.InsertTagAsync(otherId, ContentTagDimension.Bracket, "Optimized");

        var items = await _store.ListLegacyBracketTaggedItemsAsync();

        Assert.Equal(
            new[] { (ContentSourceType.Podcast, sharedKey), (ContentSourceType.Youtube, "Z"), (ContentSourceType.Youtube, sharedKey) },
            items.Select(item => (item.KeyType, item.Key)));
        Assert.Equal(new[] { "Core", "Unlimited", "cEDH" }, items[2].BracketTags);
        var youtube = Assert.IsType<ContentVideo>(await _store.GetVideoByNaturalKeyAsync(ContentSourceType.Youtube, sharedKey));
        var podcast = Assert.IsType<ContentVideo>(await _store.GetVideoByNaturalKeyAsync(ContentSourceType.Podcast, sharedKey));
        Assert.Equal(youtubeId, youtube.Id);
        Assert.Equal(podcastId, podcast.Id);
        Assert.Equal("filtered", await _store.GetDistillStatusAsync(podcast.Id));
        Assert.Null(await _store.GetVideoByNaturalKeyAsync(ContentSourceType.Podcast, "Z"));
    }

    [Fact]
    public async Task PublishRedistillAsync_NewOutput_ReplacesAllPreviousRows()
    {
        var sourceId = await InsertSourceAsync(ContentSourceType.Youtube);
        var videoId = await InsertVideoAsync(sourceId, "replace-video");
        await InsertLegacyOutputAsync(videoId);
        (int TimestampS, string Excerpt, int SortOrder)[] clips = [(24, "First clip", 0), (8, "Second clip", 1)];
        var tags = new Dictionary<string, IReadOnlyList<string>>
        {
            [ContentTagDimension.Bracket] = ["High-Power"],
            [ContentTagDimension.Archetype] = ["Aggro", "Control"]
        };

        await PublishRedistillAsync(videoId, "replace-video", clips, tags);

        await AssertDistillOutputAsync(
            videoId,
            "New summary",
            clips,
            [(ContentTagDimension.Archetype, "Aggro"), (ContentTagDimension.Archetype, "Control"), (ContentTagDimension.Bracket, "High-Power")]);
        Assert.Empty(await _store.ListLegacyBracketTaggedItemsAsync());
    }

    [Fact]
    public async Task PublishRedistillAsync_DuplicateTag_RestoresAllPreviousRows()
    {
        var sourceId = await InsertSourceAsync(ContentSourceType.Youtube);
        var videoId = await InsertVideoAsync(sourceId, "rollback-video");
        await InsertLegacyOutputAsync(videoId);
        var tags = new Dictionary<string, IReadOnlyList<string>>
        {
            [ContentTagDimension.Bracket] = ["High-Power", "High-Power"]
        };

        var exception = await Assert.ThrowsAsync<SqliteException>(() =>
            PublishRedistillAsync(videoId, "rollback-video", [(24, "New clip", 0)], tags));

        Assert.Equal(2067, exception.SqliteExtendedErrorCode);
        await AssertDistillOutputAsync(videoId, "Old summary", [(12, "Old clip", 0)], [(ContentTagDimension.Bracket, "Optimized")]);
        var legacy = Assert.Single(await _store.ListLegacyBracketTaggedItemsAsync());
        Assert.Equal("rollback-video", legacy.Key);
        Assert.Equal("Optimized", Assert.Single(legacy.BracketTags));
    }

    [Fact]
    public async Task ListVideosPendingDistillAsync_AfterLegacyStoreCalls_ReturnsSameVideos()
    {
        var sourceId = await InsertSourceAsync(ContentSourceType.Youtube);
        var pendingId = await InsertVideoAsync(sourceId, "pending-video", transcriptStatus: TranscriptStatus.Captions);
        await _store.InsertTranscriptAsync(pendingId, TranscriptSource.Captions, "Pending transcript");
        var distilledId = await InsertVideoAsync(sourceId, "distilled-video", transcriptStatus: TranscriptStatus.Captions);
        await _store.InsertTranscriptAsync(distilledId, TranscriptSource.Captions, "Distilled transcript");
        await _store.SetDistillStatusAsync(distilledId, "distilled");
        await InsertLegacyOutputAsync(distilledId);
        var before = await _store.ListVideosPendingDistillAsync(sourceId);
        Assert.Equal(pendingId, Assert.Single(before).Id);

        var legacy = Assert.Single(await _store.ListLegacyBracketTaggedItemsAsync());
        var video = Assert.IsType<ContentVideo>(await _store.GetVideoByNaturalKeyAsync(legacy.KeyType, legacy.Key));
        await PublishRedistillAsync(video.Id, legacy.Key, [], new Dictionary<string, IReadOnlyList<string>>());

        var after = await _store.ListVideosPendingDistillAsync(sourceId);
        Assert.Equal<ContentVideo>(before, after);
    }

    private Task<long> InsertSourceAsync(string sourceType)
        => _sourceStore.InsertSourceAsync(sourceType, sourceType, sourceType, $"https://example.test/{sourceType}");

    private async Task PublishRedistillAsync(
        long videoId,
        string key,
        IReadOnlyList<(int TimestampS, string Excerpt, int SortOrder)> clips,
        IReadOnlyDictionary<string, IReadOnlyList<string>> tags)
    {
        var index = new ContentSiteIndexStore(_dbPath);
        await index.EnsureSchemaAsync();
        var indexRow = new ContentSiteIndexRow
        {
            Id = 0,
            Source = "test-source",
            Title = "Test video",
            VideoUrl = $"https://www.youtube.com/watch?v={key}",
            ArtifactPath = ContentArtifactWriter.ComputeRelativeArtifactPath("test-source", key),
            IndexedUtc = DateTimeOffset.UtcNow,
            YoutubeVideoId = key,
            ArchetypeTags = [],
            BracketTags = [],
            CardCategoryTags = [],
        };
        var publisher = new ContentRevisionPublisher(_store, index);
        await publisher.PublishRedistillAsync(videoId, indexRow, "New summary", clips, tags,
            static commit => commit(), static (_, _) => { });
    }

    private Task<long> InsertVideoAsync(
        long sourceId, string? youtubeId, string? rssGuid = null, string transcriptStatus = TranscriptStatus.Pending)
        => _store.InsertVideoAsync(sourceId, youtubeId, rssGuid, "Test item", "https://example.test/item", null, transcriptStatus);

    private async Task InsertLegacyOutputAsync(long videoId)
    {
        await _store.InsertSummaryAsync(videoId, "Old summary");
        await _store.InsertClipAsync(videoId, 12, "Old clip", 0);
        await _store.InsertTagAsync(videoId, ContentTagDimension.Bracket, "Optimized");
    }

    private async Task AssertDistillOutputAsync(
        long videoId,
        string summary,
        IReadOnlyList<(int TimestampS, string Excerpt, int SortOrder)> clips,
        IReadOnlyList<(string Dimension, string TagValue)> tags)
    {
        await using var connection = new SqliteConnection($"Data Source={Path.GetFullPath(_dbPath)}");
        await connection.OpenAsync();
        var parameters = new { videoId };
        var summaries = await connection.QueryAsync<string>(
            "SELECT body FROM content_summaries WHERE video_id = @videoId", parameters);
        var storedClips = await connection.QueryAsync<(int TimestampS, string Excerpt, int SortOrder)>(
            "SELECT timestamp_s, excerpt, sort_order FROM content_clips WHERE video_id = @videoId ORDER BY sort_order", parameters);
        var storedTags = await connection.QueryAsync<(string Dimension, string TagValue)>(
            "SELECT dimension, tag_value FROM content_tags WHERE video_id = @videoId ORDER BY dimension, tag_value", parameters);

        Assert.Equal(summary, Assert.Single(summaries));
        Assert.Equal(clips, storedClips);
        Assert.Equal(tags, storedTags);
    }
}
