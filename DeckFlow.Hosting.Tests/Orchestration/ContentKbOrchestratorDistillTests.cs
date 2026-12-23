using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Orchestration;

namespace DeckFlow.Core.Tests;

/// <summary>
/// Verifies distillation and revision publication with relational content stores.
/// </summary>
public sealed class ContentKbOrchestratorDistillTests
{
    private const long SourceId = 1;
    private const long VideoId = 42;
    private const string YoutubeVideoId = "abc123";
    private const string Transcript = "This is a test transcript for re-distillation.";

    // The natural key the orchestrator derives: youtube_video_id when set.
    private const string NaturalKey = YoutubeVideoId;

    private static ContentKbOrchestrator CreateOrchestrator(
        ContentSourceStore sourceStore,
        ContentVideoStore videoStore,
        ContentSiteIndexStore indexStore,
        ILlmDistillationService distiller,
        string artifactRoot)
    {
        return new ContentKbOrchestrator(
            sourceStore,
            videoStore,
            indexStore,
            new ContentRevisionPublisher(videoStore, indexStore),
            new ThrowingBlockedVideoStore(),
            new FakeContentHarvestRunStore(),
            new FakeLlmSpendLedger(),
            new ThrowingWhisperSpendLedger(),
            distiller,
            new ThrowingYouTubeChannelVideoLister(),
            new ThrowingTranscriptSource(),
            new ThrowingFfmpegAudioChunker(),
            () => DateTimeOffset.Parse("2026-06-15T00:00:00Z"),
            new ContentKbOrchestratorOptions
            {
                ArtifactRoot = artifactRoot,
            });
    }

    /// <summary>Verifies that explicit redistillation resets approval and preserves publication visibility.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DistillAsync_ApprovedOrPublishedVideo_ResetsApprovalOnExplicitRedistill(bool published)
    {
        // Why: the fake's default clips all sit at 0s, which clip validation rejects.
        var distiller = new FakeLlmDistillationService { ClipsResult = new ClipsResult([new ClipItem(10, "first"), new ClipItem(20, "second"), new ClipItem(30, "third")], new TokenUsage(200, 20)) };
        var artifactRoot = Directory.CreateTempSubdirectory("deckflow-redistill-");
        var dbPath = Path.Combine(artifactRoot.FullName, "content-kb.db");
        var indexStore = new ContentSiteIndexStore(dbPath);
        try
        {
            // Why: Targeted publication commits the index and video output on the same database connection.
            var sourceStore = new ContentSourceStore(dbPath);
            var sourceId = await sourceStore.InsertSourceAsync("test-source", "Test Source", ContentSourceType.Youtube, "https://www.youtube.com/@test");
            Assert.Equal(SourceId, sourceId);
            await sourceStore.SetEnabledAsync(sourceId, true);
            var videoStore = new ContentVideoStore(dbPath);
            var videoId = await videoStore.InsertVideoAsync(sourceId, YoutubeVideoId, null, "Test video",
                $"https://www.youtube.com/watch?v={YoutubeVideoId}", publishedUtc: null, transcriptStatus: TranscriptStatus.Captions);
            await videoStore.InsertTranscriptAsync(videoId, TranscriptStatus.Captions, Transcript);
            var orchestrator = CreateOrchestrator(sourceStore, videoStore, indexStore, distiller, artifactRoot.FullName);
            var original = await orchestrator.DistillAsync(limit: 1, dryRun: false, isSubscriptionProvider: true);
            Assert.Equal(NaturalKey, Assert.Single(original.DistilledVideos).NaturalKeyValue);
            Assert.Equal(1, await indexStore.SetApprovalStatusAsync(ContentSourceType.Youtube, NaturalKey, "approved"));

            var exportedUtc = DateTimeOffset.Parse("2026-06-16T00:00:00Z");
            if (published)
            {
                Assert.Equal(1, await indexStore.MarkExportedAsync([(ContentSourceType.Youtube, NaturalKey)], exportedUtc));
            }

            var updated = await orchestrator.DistillAsync(
                limit: 1, dryRun: false, isSubscriptionProvider: true, redistill: true, videoIds: [NaturalKey]);

            Assert.Equal(1, updated.VideosDistilled);
            Assert.Equal(1, updated.LlmCalls);
            Assert.Equal(0m, updated.LlmSpendUsd);
            var distilled = Assert.Single(updated.DistilledVideos);
            Assert.Equal(ContentSourceType.Youtube, distilled.NaturalKeyType);
            Assert.Equal(NaturalKey, distilled.NaturalKeyValue);
            Assert.Equal(3, distilled.ClipCount);
            var row = Assert.IsType<ContentSiteIndexRow>(await indexStore.GetByNaturalKeyAsync(ContentSourceType.Youtube, NaturalKey));
            Assert.Equal("pending", row.ApprovalStatus);
            Assert.Equal<DateTimeOffset?>(published ? exportedUtc : null, row.PushedToProdUtc);
            Assert.Equal(published, row.IsVisible);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearPool(new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}"));
            artifactRoot.Delete(recursive: true);
        }
    }

    private static ContentKbOrchestrator CreateOrchestrator(
        IContentVideoStore videoStore,
        ILlmDistillationService distiller)
    {
        var sourceStore = new FakeContentSourceStore(
        [
            new ContentSource
            {
                Id = SourceId,
                SourceSlug = "test-source",
                DisplayName = "Test Source",
                SourceType = ContentSourceType.Youtube,
                SourceUrl = "https://www.youtube.com/@test",
                IsEnabled = true,
                CreatedUtc = DateTimeOffset.Parse("2026-06-15T00:00:00Z"),
            }
        ]);

        return new ContentKbOrchestrator(
            sourceStore,
            videoStore,
            new FakeContentSiteIndexStore(),
            new ThrowingContentRevisionPublisher(),
            new ThrowingBlockedVideoStore(),
            new FakeContentHarvestRunStore(),
            new FakeLlmSpendLedger(),
            new ThrowingWhisperSpendLedger(),
            distiller,
            new ThrowingYouTubeChannelVideoLister(),
            new ThrowingTranscriptSource(),
            new ThrowingFfmpegAudioChunker(),
            () => DateTimeOffset.Parse("2026-06-15T00:00:00Z"),
            new ContentKbOrchestratorOptions
            {
                ArtifactRoot = Path.Combine(Path.GetTempPath(), "deckflow-redistill-tests"),
            });
    }

    [Fact]
    public async Task DistillAsync_ClassifierDropsExplicitRedistill_ReportsOnlyKeptExisting()
    {
        var videoStore = new DistillTestVideoStore();
        videoStore.AddPending(SourceId, VideoId, YoutubeVideoId, Transcript);
        videoStore.SetDistillStatus(VideoId, DistillationValidation.DistillStatusDistilled);
        var distiller = new ConfigurableDistillationService(clipCount: 3, verdict: "drop")
        {
            ClassificationReason = "  off-topic\n\t  vlog  ",
        };

        var result = await CreateOrchestrator(videoStore, distiller).DistillAsync(
            limit: 1, dryRun: false, isSubscriptionProvider: true, redistill: true, videoIds: [NaturalKey]);

        Assert.True(result.Success);
        Assert.Equal(new KeptDistillVideoResult(NaturalKey, "off-topic vlog"),
            Assert.Single(result.KeptVideos));
        Assert.Equal(0, result.VideosDistilled);
        Assert.Equal(0, result.VideosFiltered);
        Assert.Equal(0, result.DistillFailed);
        Assert.Empty(result.DistilledVideos);
        Assert.Empty(result.FailedVideoIds);
        Assert.Empty(result.SkippedVideoIds);
        Assert.Equal(0, distiller.CombinedCalls);
        Assert.False(videoStore.ClearDistillOutputCalled);
        Assert.Equal(DistillationValidation.DistillStatusDistilled, await videoStore.GetDistillStatusAsync(VideoId));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \n\t ")]
    public async Task DistillAsync_ClassifierDropsExplicitRedistillWithoutReason_ReportsFallback(string? reason)
    {
        var videoStore = new DistillTestVideoStore();
        videoStore.AddPending(SourceId, VideoId, YoutubeVideoId, Transcript);
        videoStore.SetDistillStatus(VideoId, DistillationValidation.DistillStatusDistilled);
        var distiller = new ConfigurableDistillationService(clipCount: 3, verdict: "drop")
        {
            ClassificationReason = reason!,
        };

        var result = await CreateOrchestrator(videoStore, distiller).DistillAsync(
            limit: 1, dryRun: false, isSubscriptionProvider: true, redistill: true, videoIds: [NaturalKey]);

        Assert.Equal(new KeptDistillVideoResult(NaturalKey, "classifier dropped the new distill"),
            Assert.Single(result.KeptVideos));
    }
}

/// <summary>
/// Minimal <see cref="IContentVideoStore"/> supporting distill status control and
/// ClearDistillOutput tracking for the redistill tests.
/// </summary>
internal sealed class DistillTestVideoStore : IContentVideoStore
{
    /// <inheritdoc />
    public Task<int> DeleteByCreatorAsync(CreatorIdentity identity, CancellationToken cancellationToken = default) => Task.FromResult(0);
    private readonly Dictionary<long, List<ContentVideo>> _pendingBySource = [];
    private readonly Dictionary<long, ContentTranscriptBody> _transcriptsByVideoId = [];
    private readonly Dictionary<long, string> _distillStatusByVideoId = [];

    /// <summary>Gets whether <see cref="ClearDistillOutputAsync"/> was called for any video.</summary>
    public bool ClearDistillOutputCalled { get; private set; }

    /// <summary>Seeds a pending video with a transcript so the orchestrator can find it.</summary>
    public void AddPending(long sourceId, long videoId, string youtubeVideoId, string transcriptBody)
    {
        var video = new ContentVideo
        {
            Id = videoId,
            SourceId = sourceId,
            YoutubeVideoId = youtubeVideoId,
            Title = $"Test Video {youtubeVideoId}",
            VideoUrl = $"https://www.youtube.com/watch?v={youtubeVideoId}",
            TranscriptStatus = TranscriptStatus.Captions,
            CreatedUtc = DateTimeOffset.Parse("2026-06-15T00:00:00Z"),
        };

        if (!_pendingBySource.TryGetValue(sourceId, out var videos))
        {
            videos = [];
            _pendingBySource[sourceId] = videos;
        }

        videos.Add(video);
        _transcriptsByVideoId[videoId] = new ContentTranscriptBody
        {
            Body = transcriptBody,
            Source = TranscriptSource.Captions,
        };
    }

    /// <summary>Pre-sets the distill status to simulate an already-distilled video.</summary>
    public void SetDistillStatus(long videoId, string status) => _distillStatusByVideoId[videoId] = status;

    public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<IReadOnlyList<ContentVideo>> ListVideosPendingDistillAsync(long sourceId, CancellationToken cancellationToken = default)
        // Why: Match the SQLite pending query so explicit re-distill must use its candidate lookup.
        => Task.FromResult<IReadOnlyList<ContentVideo>>(
            (_pendingBySource.GetValueOrDefault(sourceId) ?? [])
            .Where(video => _distillStatusByVideoId.GetValueOrDefault(video.Id) != DistillationValidation.DistillStatusDistilled)
            .ToArray());

    public Task<IReadOnlyList<PendingDistillProjection>> ListPendingDistillDisplayAsync(long sourceId, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<PendingDistillProjection>>(
            (_pendingBySource.GetValueOrDefault(sourceId) ?? [])
            .Select(video => new PendingDistillProjection
            {
                YoutubeVideoId = video.YoutubeVideoId,
                Title = video.Title,
                VideoUrl = video.VideoUrl,
                PublishedUtc = video.PublishedUtc,
                DistillStatus = null,
            })
            .ToArray());

    public Task<ContentTranscriptBody?> GetLatestTranscriptAsync(long videoId, CancellationToken cancellationToken = default)
        => Task.FromResult(_transcriptsByVideoId.GetValueOrDefault(videoId));

    public Task<string?> GetDistillStatusAsync(long videoId, CancellationToken cancellationToken = default)
        => Task.FromResult(_distillStatusByVideoId.GetValueOrDefault(videoId));

    public Task SetDistillStatusAsync(long videoId, string status, CancellationToken cancellationToken = default)
    {
        _distillStatusByVideoId[videoId] = status;
        return Task.CompletedTask;
    }

    public Task ClearDistillOutputAsync(long videoId, CancellationToken cancellationToken = default)
    {
        ClearDistillOutputCalled = true;
        _distillStatusByVideoId.Remove(videoId);
        return Task.CompletedTask;
    }

    // Distill path writes — no-op for test assertions
    public Task<long> InsertSummaryAsync(long videoId, string body, CancellationToken cancellationToken = default)
        => Task.FromResult(1L);

    public Task<long> InsertClipAsync(long videoId, int timestampS, string excerpt, int sortOrder, CancellationToken cancellationToken = default)
        => Task.FromResult(1L);

    public Task<long> InsertTagAsync(long videoId, string dimension, string tagValue, CancellationToken cancellationToken = default)
        => Task.FromResult(1L);

    // Remaining interface members not used in distill path
    public Task<long> InsertVideoAsync(long sourceId, string? youtubeVideoId, string? rssGuid, string title, string videoUrl, DateTimeOffset? publishedUtc, string transcriptStatus, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task<IReadOnlyList<LegacyBracketTaggedItem>> ListLegacyBracketTaggedItemsAsync(CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task<ContentVideo?> GetVideoByNaturalKeyAsync(
        string keyType,
        string key,
        CancellationToken cancellationToken = default)
        => Task.FromResult(keyType == ContentSourceType.Youtube
            ? _pendingBySource.Values.SelectMany(videos => videos).SingleOrDefault(video => video.YoutubeVideoId == key)
            : null);

    public Task<ContentVideo?> GetVideoByYoutubeIdAsync(long sourceId, string youtubeVideoId, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task UpdateTranscriptStatusAsync(long videoId, string status, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task<long> InsertTranscriptAsync(long videoId, string source, string body, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task DeleteVideoAsync(long videoId, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task<int> DeleteVideoByYoutubeIdAsync(string youtubeVideoId, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task<int> CountTranscriptsByVideoAsync(long videoId, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task<int> CountSummariesByVideoAsync(long videoId, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task<int> CountClipsByVideoAsync(long videoId, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();

    public Task<int> CountTagsByVideoAsync(long videoId, CancellationToken cancellationToken = default)
        => throw new NotImplementedException();
}
