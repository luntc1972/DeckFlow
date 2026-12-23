using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Orchestration;

namespace DeckFlow.Core.Tests;

/// <summary>
/// Integration-style tests for the <see cref="ContentKbOrchestrator"/> redistill flag
/// using in-memory fake stores (no SQLite, no mocking library).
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
        IContentVideoStore videoStore,
        ILlmDistillationService? distiller = null,
        string? artifactRoot = null,
        IContentSiteIndexStore? indexStore = null)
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
            indexStore ?? new FakeContentSiteIndexStore(),
            // Why: Tests on real stores exercise the real publication; fakes must never reach it.
            videoStore is ContentVideoStore realVideoStore && indexStore is ContentSiteIndexStore realIndexStore
                ? new ContentRevisionPublisher(realVideoStore, realIndexStore)
                : new ThrowingContentRevisionPublisher(),
            new ThrowingBlockedVideoStore(),
            new FakeContentHarvestRunStore(),
            new FakeLlmSpendLedger(),
            new ThrowingWhisperSpendLedger(),
            distiller ?? new FakeLlmDistillationService(),
            new ThrowingYouTubeChannelVideoLister(),
            new ThrowingTranscriptSource(),
            new ThrowingFfmpegAudioChunker(),
            () => DateTimeOffset.Parse("2026-06-15T00:00:00Z"),
            new ContentKbOrchestratorOptions
            {
                ArtifactRoot = artifactRoot ?? Path.Combine(Path.GetTempPath(), "deckflow-redistill-tests"),
            });
    }

    [Theory]
    [InlineData(false, new[] { "cEDH" }, new[] { "cEDH", "Unlimited" })]
    [InlineData(true, new[] { "cEDH" }, new[] { "cEDH", "Unlimited" })]
    [InlineData(false, new[] { "High-Power" }, new[] { "High-Power" })]
    [InlineData(false, new[] { "cEDH", "Unlimited" }, new[] { "cEDH", "Unlimited" })]
    [InlineData(false, new[] { "CEDH" }, new[] { "CEDH", "Unlimited" })]
    [InlineData(false, new[] { "cEDH", "unlimited" }, new[] { "cEDH", "unlimited" })]
    public async Task DistillAsync_ExtractedBracketTags_StoresUnlimitedExactlyWhenImplied(
        bool targeted, string[] extractedTags, string[] expectedTags)
    {
        var videoStore = new FakeContentVideoStore();
        videoStore.AddPending(SourceId, new ContentVideo
        {
            Id = VideoId,
            SourceId = SourceId,
            YoutubeVideoId = YoutubeVideoId,
            Title = "Bracket tag test video",
            VideoUrl = $"https://www.youtube.com/watch?v={YoutubeVideoId}",
            TranscriptStatus = TranscriptStatus.Captions,
            CreatedUtc = DateTimeOffset.Parse("2026-06-15T00:00:00Z"),
        }, Transcript);
        var distiller = new FakeLlmDistillationService
        {
            BracketTags = extractedTags,
            ClipsResult = new ClipsResult(
                [new ClipItem(10, "first"), new ClipItem(20, "second"), new ClipItem(30, "third")],
                new TokenUsage(200, 20)),
        };
        var artifactRoot = Directory.CreateTempSubdirectory("deckflow-bracket-tags-");
        try
        {
            var result = await CreateOrchestrator(videoStore, distiller, artifactRoot.FullName).DistillAsync(
                limit: 1,
                dryRun: false,
                isSubscriptionProvider: true,
                videoIds: targeted ? [NaturalKey] : null,
                cancellationToken: CancellationToken.None);

            Assert.True(result.Success);
            Assert.Equal(NaturalKey, Assert.Single(result.DistilledVideos).NaturalKeyValue);
            Assert.Equal(expectedTags, videoStore.Tags
                .Where(tag => tag.VideoId == VideoId && tag.Dimension == ContentTagDimension.Bracket)
                .Select(tag => tag.Value));
        }
        finally
        {
            artifactRoot.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task DistillAsync_DefaultRedistillFalse_SkipsAlreadyDistilledTargetedVideo()
    {
        var videoStore = new DistillTestVideoStore();
        videoStore.AddPending(SourceId, VideoId, YoutubeVideoId, Transcript);
        videoStore.SetDistillStatus(VideoId, DistillationValidation.DistillStatusDistilled);

        // redistill omitted (defaults to false) — the video is in videoIds but already distilled
        var result = await CreateOrchestrator(videoStore).DistillAsync(
            limit: 10,
            dryRun: true,
            isSubscriptionProvider: true,
            videoIds: [NaturalKey],
            progress: null,
            cancellationToken: CancellationToken.None);

        Assert.True(result.Success);
        // Why: WouldRun=0 proves the already-distilled skip was NOT bypassed.
        Assert.Equal(0, result.WouldRun);
        Assert.False(videoStore.ClearDistillOutputCalled, "ClearDistillOutputAsync must not be called when redistill=false");
    }

    [Fact]
    public async Task DistillAsync_RedistillTrue_ReprocessesTargetedDistilledVideo()
    {
        var videoStore = new DistillTestVideoStore();
        videoStore.AddPending(SourceId, VideoId, YoutubeVideoId, Transcript);
        videoStore.SetDistillStatus(VideoId, DistillationValidation.DistillStatusDistilled);

        // redistill=true with the video in videoIds — the already-distilled skip is bypassed
        var result = await CreateOrchestrator(videoStore).DistillAsync(
            limit: 10,
            dryRun: true,
            isSubscriptionProvider: true,
            redistill: true,
            videoIds: [NaturalKey],
            progress: null,
            cancellationToken: CancellationToken.None);

        Assert.True(result.Success);
        // Why: WouldRun=1 proves the skip was bypassed and the video was counted for re-distillation.
        Assert.Equal(1, result.WouldRun);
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
            var orchestrator = CreateOrchestrator(videoStore, distiller, artifactRoot.FullName, indexStore);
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
