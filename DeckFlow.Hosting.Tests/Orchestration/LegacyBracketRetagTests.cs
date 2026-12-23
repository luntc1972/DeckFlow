using System.Collections;
using System.Text.Json;
using Dapper;
using DeckFlow.Core.Content;
using DeckFlow.Core.Integration;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Orchestration;
using Microsoft.Data.Sqlite;

namespace DeckFlow.Core.Tests;

/// <summary>Exercises targeted distillation and retag reports against a file-backed content store.</summary>
public sealed class LegacyBracketRetagTests : IDisposable
{
    private const string Transcript = "A transcript for a Commander deck discussion.";
    private const string Distilled = "distilled";
    private const string Filtered = "filtered";
    private readonly string _root;
    private readonly string _databasePath;
    private readonly ContentSourceStore _sources;
    private readonly ContentVideoStore _videos;
    private readonly ContentSiteIndexStore _index;

    /// <summary>Creates an isolated database and artifact directory for each test.</summary>
    public LegacyBracketRetagTests()
    {
        _root = Directory.CreateTempSubdirectory("deckflow-retag-").FullName;
        _databasePath = Path.Combine(_root, "content.db");
        _sources = new ContentSourceStore(_databasePath);
        _videos = new ContentVideoStore(_databasePath);
        _index = new ContentSiteIndexStore(_databasePath);
    }

    private string ArtifactRoot => Path.Combine(_root, "artifacts");

    private string PreviewPath => Path.Combine(_root, "preview.json");

    private string ApplyPath => Path.Combine(_root, "apply.json");

    /// <inheritdoc />
    public void Dispose()
    {
        using var connection = new SqliteConnection($"Data Source={_databasePath}");
        SqliteConnection.ClearPool(connection);
        Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData("Optimized", true)]
    [InlineData("Optimized", false)]
    [InlineData("cEDH", true)]
    public async Task RedistillItemAsync_LegacyItem_ReplacesOutputRegardlessOfSourceEnablement(string legacyTag, bool enabled)
    {
        var sourceId = await InsertSourceAsync();
        await _sources.SetEnabledAsync(sourceId, enabled);
        var videoId = await InsertVideoAsync(sourceId, "legacy", legacyTag, Distilled);

        var result = await CreateOrchestrator(new ConfigurableDistillationService(clipCount: 3))
            .RedistillItemAsync(ContentSourceType.Youtube, "legacy", isSubscriptionProvider: true);

        Assert.Equal(Distilled, result.Outcome);
        Assert.Equal(ContentSourceType.Youtube, result.KeyType);
        Assert.Equal("legacy", result.Key);
        Assert.Equal(new[] { "cEDH", "Unlimited" }, result.BracketTags);
        Assert.Equal(Distilled, await _videos.GetDistillStatusAsync(videoId));
        var output = await ReadOutputAsync(videoId);
        Assert.Equal("summary", Assert.Single(output.Summaries));
        Assert.Equal(new[] { (30, "clip-0", 0), (60, "clip-1", 1), (90, "clip-2", 2) }, output.Clips);
        Assert.Equal(new[] { "Unlimited", "cEDH" },
            output.Tags.Where(tag => tag.Dimension == ContentTagDimension.Bracket).Select(tag => tag.TagValue));
        Assert.Contains((ContentTagDimension.Archetype, "combo"), output.Tags);
        Assert.Contains((ContentTagDimension.CardCategory, "win-cons"), output.Tags);
        Assert.Empty(await _videos.ListLegacyBracketTaggedItemsAsync());
    }

    [Fact]
    public async Task RedistillItemAsync_UnknownKeyType_ReturnsNotFound()
    {
        var distiller = new CountingDistillationService();
        var orchestrator = CreateOrchestrator(distiller);

        var result = await orchestrator.RedistillItemAsync("unknown", "item", isSubscriptionProvider: true);

        Assert.Equal(RedistillItemResult.NotFound, result.Outcome);
        Assert.Equal(0, distiller.Calls);
    }

    [Fact]
    public async Task RedistillItemAsync_ClassifierDrop_PreservesIndexRowAndReportsAdvisory()
    {
        var sourceId = await InsertSourceAsync();
        var videoId = await InsertVideoAsync(sourceId, "advisory", "Optimized", Distilled);
        await _index.UpsertContentColumnsOnlyAsync(new ContentSiteIndexRow
        {
            Id = 0,
            Source = ContentSourceType.Youtube,
            Title = "Test item",
            VideoUrl = "https://www.youtube.com/watch?v=advisory",
            ArtifactPath = "content-kb/youtube/advisory.md",
            IndexedUtc = DateTimeOffset.UtcNow,
            YoutubeVideoId = "advisory",
            ArchetypeTags = [],
            BracketTags = ["Optimized"],
            CardCategoryTags = [],
        });
        var original = await _index.GetByNaturalKeyAsync(ContentSourceType.Youtube, "advisory");
        Assert.NotNull(original);

        var retag = new LegacyBracketRetag(_videos,
            CreateOrchestrator(new ConfigurableDistillationService(clipCount: 3, verdict: "drop")));
        await retag.PreviewAsync(PreviewPath);
        var applied = await retag.ApplyAsync(PreviewPath, ApplyPath, isSubscriptionProvider: true);

        var result = Assert.Single(applied.Items);
        Assert.Equal(Distilled, result.Outcome);
        Assert.Equal(new ClassificationResult("drop", "test"), result.ClassifierAdvisory);
        Assert.Equal(Distilled, await _videos.GetDistillStatusAsync(videoId));
        var updated = await _index.GetByNaturalKeyAsync(ContentSourceType.Youtube, "advisory");
        Assert.NotNull(updated);
        Assert.Equal(original.Id, updated.Id);
        Assert.Equal(new[] { "cEDH", "Unlimited" }, updated.BracketTags);
        Assert.Empty(await _videos.ListLegacyBracketTaggedItemsAsync());
        using var saved = JsonDocument.Parse(await File.ReadAllTextAsync(ApplyPath));
        var advisory = saved.RootElement.GetProperty("Items")[0].GetProperty("ClassifierAdvisory");
        Assert.Equal("drop", advisory.GetProperty("Verdict").GetString());
        Assert.Equal("test", advisory.GetProperty("Reason").GetString());
    }

    [Fact]
    public async Task ApplyAsync_MeteredProvider_RefusesWithoutDistillationAndAllowsPreview()
    {
        var sourceId = await InsertSourceAsync();
        await InsertVideoAsync(sourceId, "metered", "Core", Distilled);
        var distiller = new CountingDistillationService();
        var orchestrator = CreateOrchestrator(distiller);
        var recording = new RecordingDistillOrchestrator(orchestrator);
        var retag = new LegacyBracketRetag(_videos, recording);

        var preview = await retag.PreviewAsync(PreviewPath);
        var result = await orchestrator.RedistillItemAsync(ContentSourceType.Youtube, "metered", isSubscriptionProvider: false);
        var apply = await retag.ApplyAsync(PreviewPath, ApplyPath, isSubscriptionProvider: false);

        Assert.Single(preview.Items);
        Assert.Equal("refused-metered", result.Outcome);
        Assert.NotNull(apply.RefusalReason);
        Assert.Empty(apply.Items);
        Assert.Empty(recording.Keys);
        Assert.Equal(0, distiller.Calls);
    }

    [Fact]
    public async Task ApplyAsync_ExtractionFails_PreservesOldOutputStatusAndPendingSelection()
    {
        var sourceId = await InsertSourceAsync();
        var failedId = await InsertVideoAsync(sourceId, "a-failing", "Optimized", Filtered);
        await InsertVideoAsync(sourceId, "z-succeeds", "Core", Distilled, transcript: Transcript + " Extra.");
        var pendingBefore = await _videos.ListVideosPendingDistillAsync(sourceId);
        Assert.Equal(failedId, Assert.Single(pendingBefore).Id);

        var retag = new LegacyBracketRetag(_videos, CreateOrchestrator(
            new ConfigurableDistillationService(clipCount: 3, timeoutTranscript: Transcript)));
        await retag.PreviewAsync(PreviewPath);
        var applied = await retag.ApplyAsync(PreviewPath, ApplyPath, isSubscriptionProvider: true);

        Assert.Collection(applied.Items,
            failed =>
            {
                Assert.Equal("a-failing", failed.Key);
                Assert.Equal("failed", failed.Outcome);
                Assert.Contains("timed out", failed.FailureReason);
            },
            succeeded =>
            {
                Assert.Equal("z-succeeds", succeeded.Key);
                Assert.Equal(Distilled, succeeded.Outcome);
            });
        await AssertOldOutputAsync(failedId, "Optimized");
        Assert.Equal(Filtered, await _videos.GetDistillStatusAsync(failedId));
        var pendingAfter = await _videos.ListVideosPendingDistillAsync(sourceId);
        Assert.Equal(pendingBefore.ToArray(), pendingAfter.ToArray());
        var nextPreview = await retag.PreviewAsync(PreviewPath);
        Assert.Equal("a-failing", Assert.Single(nextPreview.Items).Key);
    }

    [Fact]
    public async Task ApplyAsync_CancelledAfterFirstItem_WritesPartialReportAndRethrows()
    {
        var sourceId = await InsertSourceAsync();
        await InsertVideoAsync(sourceId, "first", "Optimized", Distilled);
        await InsertVideoAsync(sourceId, "second", "Optimized", Distilled);
        using var cancellation = new CancellationTokenSource();
        string? placeholderJson = null;
        var recording = new RecordingDistillOrchestrator(
            CreateOrchestrator(new ConfigurableDistillationService(clipCount: 3)), () =>
            {
                placeholderJson = File.ReadAllText(ApplyPath);
                cancellation.Cancel();
            });
        var retag = new LegacyBracketRetag(_videos, recording);
        var preview = await retag.PreviewAsync(PreviewPath);
        Assert.Equal(2, preview.Items.Count);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            retag.ApplyAsync(PreviewPath, ApplyPath, isSubscriptionProvider: true, cancellationToken: cancellation.Token));

        Assert.Single(recording.Keys);
        var saved = JsonSerializer.Deserialize<LegacyBracketRetagApplyReport>(await File.ReadAllTextAsync(ApplyPath));
        Assert.NotNull(saved);
        Assert.True(saved.Cancelled);
        Assert.False(saved.InProgress);
        Assert.NotNull(placeholderJson);
        using var placeholder = JsonDocument.Parse(placeholderJson);
        Assert.True(placeholder.RootElement.GetProperty("InProgress").GetBoolean());
        Assert.Equal(0, placeholder.RootElement.GetProperty("Items").GetArrayLength());
        var outcome = Assert.Single(saved.Items);
        Assert.Equal(preview.Items[0].Key, outcome.Key);
        Assert.Equal(RedistillItemResult.Distilled, outcome.Outcome);
    }

    [Fact]
    public async Task ApplyAsync_EqualKeysAcrossSources_RunsBothTypedKeysInReportOrder()
    {
        var youtubeId = await InsertVideoAsync(await InsertSourceAsync(), "shared", "Optimized", Distilled);
        var podcastId = await InsertVideoAsync(await InsertSourceAsync(ContentSourceType.Podcast),
            "shared", "optimized", Distilled, keyType: ContentSourceType.Podcast);
        var recording = new RecordingDistillOrchestrator(CreateOrchestrator(new ConfigurableDistillationService(clipCount: 3)));
        var retag = new LegacyBracketRetag(_videos, recording);

        var preview = await retag.PreviewAsync(PreviewPath);
        var applied = await retag.ApplyAsync(PreviewPath, ApplyPath, isSubscriptionProvider: true);

        Assert.Equal(2, preview.Items.Count);
        Assert.Equal(2, Assert.Single(preview.BracketTagCounts).Value);
        Assert.Contains(preview.BracketTagCounts.Keys.Single(), new[] { "Optimized", "optimized" });
        Assert.Contains(preview.Items, item => item.KeyType == ContentSourceType.Youtube && item.Key == "shared");
        Assert.Contains(preview.Items, item => item.KeyType == ContentSourceType.Podcast && item.Key == "shared");
        Assert.Equal(preview.Items.Select(item => (item.KeyType, item.Key)), recording.Keys);
        Assert.Equal(recording.Keys, applied.Items.Select(item => (item.KeyType, item.Key)));
        Assert.All(applied.Items, item => Assert.Equal(Distilled, item.Outcome));
        Assert.DoesNotContain((ContentTagDimension.Bracket, "Optimized"), (await ReadOutputAsync(youtubeId)).Tags);
        Assert.DoesNotContain((ContentTagDimension.Bracket, "optimized"), (await ReadOutputAsync(podcastId)).Tags);
    }

    [Fact]
    public async Task PreviewAsync_MultipleStoredTranscripts_ProjectsCostOfHighestId()
    {
        var sourceId = await InsertSourceAsync();
        var videoId = await InsertVideoAsync(sourceId, "legacy-video", "Optimized", Distilled, transcript: "Short.");
        var latestTranscript = string.Concat(Enumerable.Repeat(Transcript, 100));
        await _videos.InsertTranscriptAsync(videoId, TranscriptStatus.Captions, latestTranscript);
        var recording = new RecordingDistillOrchestrator(CreateOrchestrator(new CountingDistillationService()));
        var retag = new LegacyBracketRetag(_videos, recording);

        var report = await retag.PreviewAsync(PreviewPath);

        Assert.Equal(DistillationValidation.ComputeProjectedVideoCostUsd(latestTranscript),
            Assert.Single(report.Items).ProjectedCostUsd);
        Assert.Empty(recording.Keys);
    }

    [Fact]
    public async Task PreviewAsync_LegacyItems_WritesProjectionWithoutMutatingContent()
    {
        var sourceId = await InsertSourceAsync();
        var videoId = await InsertVideoAsync(sourceId, "with-transcript", "Upgraded", Distilled);
        var missingId = await InsertVideoAsync(sourceId, "no-transcript", "Core", Filtered, transcript: null);
        var recording = new RecordingDistillOrchestrator(CreateOrchestrator(new CountingDistillationService()));
        var retag = new LegacyBracketRetag(_videos, recording);

        var report = await retag.PreviewAsync(PreviewPath);

        Assert.Null(report.PublishedFileGapCount);
        var withTranscript = Assert.Single(report.Items, item => item.Key == "with-transcript");
        Assert.True(withTranscript.HasTranscript);
        Assert.Equal(DistillationValidation.ComputeProjectedVideoCostUsd(Transcript), withTranscript.ProjectedCostUsd);
        Assert.Equal(withTranscript.ProjectedCostUsd, report.TotalProjectedCostUsd);
        var withoutTranscript = Assert.Single(report.Items, item => item.Key == "no-transcript");
        Assert.False(withoutTranscript.HasTranscript);
        Assert.Equal(0m, withoutTranscript.ProjectedCostUsd);
        using var saved = JsonDocument.Parse(await File.ReadAllTextAsync(PreviewPath));
        Assert.Equal(1, saved.RootElement.GetProperty("FormatVersion").GetInt32());
        Assert.All(saved.RootElement.GetProperty("Items").EnumerateArray(), item =>
            Assert.Equal(new[] { "BracketTags", "HasTranscript", "Key", "KeyType", "ProjectedCostUsd" },
                item.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal)));

        await AssertOldOutputAsync(videoId, "Upgraded");
        await AssertOldOutputAsync(missingId, "Core");
        Assert.Equal(Distilled, await _videos.GetDistillStatusAsync(videoId));
        Assert.Equal(Filtered, await _videos.GetDistillStatusAsync(missingId));
        Assert.False(Directory.Exists(ArtifactRoot));
        Assert.Empty(recording.Keys);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{")]
    [InlineData("""{"FormatVersion":2,"Items":[{"KeyType":"youtube_channel","Key":"valid"}]}""")]
    [InlineData("""{"FormatVersion":1,"Items":[]}""")]
    public async Task ApplyAsync_InvalidPreview_RefusesBeforeCallingOrchestrator(string? json)
    {
        if (json is not null)
        {
            await File.WriteAllTextAsync(PreviewPath, json);
        }

        var recording = new RecordingDistillOrchestrator(CreateOrchestrator(new CountingDistillationService()));
        var retag = new LegacyBracketRetag(_videos, recording);

        var report = await retag.ApplyAsync(PreviewPath, ApplyPath, isSubscriptionProvider: true);

        Assert.NotNull(report.RefusalReason);
        Assert.False(report.InProgress);
        Assert.Empty(report.Items);
        Assert.Empty(recording.Keys);
        Assert.False(File.Exists(_databasePath));
    }

    [Fact]
    public async Task ApplyAsync_DuplicateTypedKey_RefusesBeforeCallingOrchestrator()
    {
        var sourceId = await InsertSourceAsync();
        await InsertVideoAsync(sourceId, "duplicate", "Optimized", Distilled);
        var recording = new RecordingDistillOrchestrator(CreateOrchestrator(new ConfigurableDistillationService(clipCount: 3)));
        var retag = new LegacyBracketRetag(_videos, recording);
        var preview = await retag.PreviewAsync(PreviewPath);
        var item = Assert.Single(preview.Items);
        await File.WriteAllTextAsync(PreviewPath, JsonSerializer.Serialize(preview with { Items = [item, item] }));

        var report = await retag.ApplyAsync(PreviewPath, ApplyPath, isSubscriptionProvider: true);

        Assert.Empty(recording.Keys);
        Assert.Contains("duplicate", report.RefusalReason);
    }

    [Fact]
    public async Task ApplyAsync_MissingReportParent_ThrowsBeforeCallingOrchestrator()
    {
        var sourceId = await InsertSourceAsync();
        var videoId = await InsertVideoAsync(sourceId, "reviewed", "Optimized", Distilled);
        var recording = new RecordingDistillOrchestrator(CreateOrchestrator(new ConfigurableDistillationService(clipCount: 3)));
        var retag = new LegacyBracketRetag(_videos, recording);
        await retag.PreviewAsync(PreviewPath);
        var reportPath = Path.Combine(_root, "missing", "apply.json");

        await Assert.ThrowsAsync<RetagReportDestinationException>(() =>
            retag.ApplyAsync(PreviewPath, reportPath, isSubscriptionProvider: true));

        Assert.Empty(recording.Keys);
        await AssertOldOutputAsync(videoId, "Optimized");
    }

    [Fact]
    public async Task ApplyAsync_LegacyItemAddedAfterPreview_OnlyRunsSavedKeys()
    {
        var sourceId = await InsertSourceAsync();
        await InsertVideoAsync(sourceId, "reviewed", "Optimized", Distilled);
        var recording = new RecordingDistillOrchestrator(CreateOrchestrator(new ConfigurableDistillationService(clipCount: 3)));
        var retag = new LegacyBracketRetag(_videos, recording);
        await retag.PreviewAsync(PreviewPath);
        var unreviewedId = await InsertVideoAsync(sourceId, "unreviewed", "Core", Distilled);

        var report = await retag.ApplyAsync(PreviewPath, ApplyPath, isSubscriptionProvider: true);

        Assert.Equal((ContentSourceType.Youtube, "reviewed"), Assert.Single(recording.Keys));
        Assert.Equal(Distilled, Assert.Single(report.Items).Outcome);
        using var saved = JsonDocument.Parse(await File.ReadAllTextAsync(ApplyPath));
        Assert.False(saved.RootElement.GetProperty("InProgress").GetBoolean());
        await AssertOldOutputAsync(unreviewedId, "Core");
        Assert.Equal("unreviewed", Assert.Single(await _videos.ListLegacyBracketTaggedItemsAsync()).Key);
    }

    [Fact]
    public async Task PreviewAsync_PublishedRoot_CountsOnlyUnmatchedLegacyTaggedFiles()
    {
        var sourceId = await InsertSourceAsync();
        await InsertVideoAsync(sourceId, "selected", "Optimized", Distilled);
        await InsertVideoAsync(await InsertSourceAsync(ContentSourceType.Podcast), "episode", "Optimized", Distilled,
            keyType: ContentSourceType.Podcast);
        var published = Directory.CreateDirectory(Path.Combine(_root, "published", "nested")).FullName;
        await File.WriteAllTextAsync(Path.Combine(published, "selected.md"), ContentArtifactWriter.ToText(
            new ContentArtifactMetadata
            {
                Source = "YouTube",
                Title = "Selected",
                Url = "https://www.youtube.com/watch?v=selected",
                YoutubeVideoId = "selected",
                ArchetypeTags = [],
                BracketTags = ["Optimized"],
                CardCategoryTags = [],
                GeneratedUtc = DateTimeOffset.UtcNow,
            },
            "Selected item summary",
            []));
        await File.WriteAllTextAsync(Path.Combine(published, "episode.md"), ContentArtifactWriter.ToText(
            new ContentArtifactMetadata
            {
                Source = "Podcast",
                Title = "Episode",
                Url = "https://example.test/episode",
                RssGuid = "episode",
                ArchetypeTags = [],
                BracketTags = ["Optimized"],
                CardCategoryTags = [],
                GeneratedUtc = DateTimeOffset.UtcNow,
            },
            "Selected podcast summary",
            []));
        await File.WriteAllTextAsync(Path.Combine(published, "legacy.md"),
            "---\nrss_guid: \"selected\"\ntags:\n  bracket: [\"cedh\"]\n---\n");
        await File.WriteAllTextAsync(Path.Combine(published, "current.md"),
            "---\nyoutube_video_id: \"not-selected\"\ntags:\n  bracket: [\"CEDH\",\"unlimited\"]\n---\n");
        var retag = new LegacyBracketRetag(_videos, CreateOrchestrator(new CountingDistillationService()));

        var measured = await retag.PreviewAsync(PreviewPath, Path.Combine(_root, "published"));
        var unmeasured = await retag.PreviewAsync(PreviewPath);

        Assert.Equal(1, measured.PublishedFileGapCount);
        Assert.Null(unmeasured.PublishedFileGapCount);
    }

    [Fact]
    public async Task ApplyAsync_FailedReplacement_LeavesItemSelectableByNextPreview()
    {
        var sourceId = await InsertSourceAsync();
        var videoId = await InsertVideoAsync(sourceId, "retry", "Optimized", Distilled);
        var retag = new LegacyBracketRetag(_videos, CreateOrchestrator(new ConfigurableDistillationService(clipCount: 3)));
        await retag.PreviewAsync(PreviewPath);
        await using (var connection = new SqliteConnection($"Data Source={_databasePath}"))
        {
            await connection.ExecuteAsync("""
                CREATE TRIGGER fail_retag_replace BEFORE INSERT ON content_summaries
                BEGIN
                    SELECT RAISE(ABORT, 'simulated retag replacement failure');
                END;
                """);
        }

        var apply = await retag.ApplyAsync(PreviewPath, ApplyPath, isSubscriptionProvider: true);

        var outcome = Assert.Single(apply.Items);
        Assert.Equal(RedistillItemResult.Failed, outcome.Outcome);
        Assert.Contains("simulated retag replacement failure", outcome.FailureReason);
        await AssertOldOutputAsync(videoId, "Optimized");
        var retry = Assert.Single((await retag.PreviewAsync(PreviewPath)).Items);
        Assert.Equal(ContentSourceType.Youtube, retry.KeyType);
        Assert.Equal("retry", retry.Key);
        Assert.Equal("Optimized", Assert.Single(retry.BracketTags));
    }

    [Fact]
    public async Task PublishRedistillAsync_CancelsAfterFirstInsert_RollsBackAllOutput()
    {
        const string key = "rollback";
        var videoId = await InsertVideoAsync(await InsertSourceAsync(), key, "Optimized", Distilled);
        using var cancellation = new CancellationTokenSource();
        var clips = new CancellingClipList(cancellation);
        var tags = new Dictionary<string, IReadOnlyList<string>>
        {
            [ContentTagDimension.Bracket] = ["Unlimited"],
        };

        await _index.EnsureSchemaAsync();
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
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ContentRevisionPublisher(_videos, _index).PublishRedistillAsync(videoId, indexRow, "Replacement summary", clips, tags,
                static commit => commit(), static (_, _) => { }, cancellation.Token));

        Assert.True(cancellation.IsCancellationRequested);
        await AssertOldOutputAsync(videoId, "Optimized");
    }

    /// <summary>Verifies that explicit re-distill preserves a published revision until validation succeeds.</summary>
    [Theory]
    [InlineData("drop", 3, null, 0)]
    [InlineData("keep", 3, "extraction failed", 1)]
    [InlineData("keep", 1, null, 1)]
    public async Task DistillAsync_RejectedExplicitRedistill_PreservesPublishedOutput(
        string verdict, int clipCount, string? extractionError, int expectedFailures)
    {
        const string key = "published";
        const string sourceSlug = ContentSourceType.Youtube;
        var sourceId = await InsertSourceAsync();
        await _sources.SetEnabledAsync(sourceId, true);
        var videoId = await InsertVideoAsync(sourceId, key, "Optimized", Distilled);
        var artifactPath = ContentArtifactWriter.WriteFile(ArtifactRoot, sourceSlug, key, "Old artifact");
        var promptPath = ContentArtifactWriter.WritePromptFile(ArtifactRoot, sourceSlug, key, "Old prompt");
        var exportedUtc = DateTimeOffset.Parse("2026-06-16T00:00:00Z");
        await _index.UpsertContentColumnsOnlyAsync(new ContentSiteIndexRow
        {
            Id = 0,
            Source = sourceSlug,
            Title = "Test item",
            VideoUrl = "https://www.youtube.com/watch?v=published",
            ArtifactPath = ContentArtifactWriter.ComputeRelativeArtifactPath(sourceSlug, key),
            IndexedUtc = exportedUtc,
            YoutubeVideoId = key,
            ArchetypeTags = [],
            BracketTags = ["Optimized"],
            CardCategoryTags = [],
        });
        Assert.Equal(1, await _index.SetApprovalStatusAsync(ContentSourceType.Youtube, key, "approved"));
        Assert.Equal(1, await _index.MarkExportedAsync([(ContentSourceType.Youtube, key)], exportedUtc));
        var originalRow = Assert.IsType<ContentSiteIndexRow>(
            await _index.GetByNaturalKeyAsync(ContentSourceType.Youtube, key));
        Assert.True(originalRow.IsVisible);

        var distiller = new ConfigurableDistillationService(clipCount, verdict, combinedFailureMessage: extractionError);
        var result = await CreateOrchestrator(distiller).DistillAsync(
            limit: 1, dryRun: false, isSubscriptionProvider: true, redistill: true, videoIds: [key]);

        Assert.True(result.Success);
        Assert.Equal(0, result.VideosDistilled);
        Assert.Equal(0, result.VideosFiltered);
        Assert.Equal(expectedFailures, result.DistillFailed);
        Assert.Equal(expectedFailures == 0 ? Array.Empty<string>() : new[] { key }, result.FailedVideoIds);
        var row = Assert.IsType<ContentSiteIndexRow>(await _index.GetByNaturalKeyAsync(ContentSourceType.Youtube, key));
        Assert.Equal(originalRow.Id, row.Id);
        Assert.Equal(originalRow.ApprovalStatus, row.ApprovalStatus);
        Assert.Equal(originalRow.PushedToProdUtc, row.PushedToProdUtc);
        Assert.True(row.IsVisible);
        Assert.Equal("Old artifact", await File.ReadAllTextAsync(artifactPath));
        Assert.Equal("Old prompt", await File.ReadAllTextAsync(promptPath));
        Assert.Equal(Distilled, await _videos.GetDistillStatusAsync(videoId));
        await AssertOldOutputAsync(videoId, "Optimized");
    }

    /// <summary>Verifies that a missing requested ID leaves the eligible live re-distill successful.</summary>
    [Fact]
    public async Task DistillAsync_ExplicitRedistillWithUnknownId_DistillsEligibleAndReportsSkipped()
    {
        const string key = "eligible";
        const string unknown = "unknown";
        var sourceId = await InsertSourceAsync();
        await _sources.SetEnabledAsync(sourceId, true);
        var videoId = await InsertVideoAsync(sourceId, key, "Optimized", Distilled);
        var progress = new RecordingOrchestratorProgress();

        var result = await CreateOrchestrator(new ConfigurableDistillationService(clipCount: 3)).DistillAsync(
            limit: 1, dryRun: false, isSubscriptionProvider: true, redistill: true,
            videoIds: [key, unknown, unknown], progress: progress);

        Assert.True(result.Success);
        Assert.Equal(1, result.VideosDistilled);
        Assert.Equal(key, Assert.Single(result.DistilledVideos).NaturalKeyValue);
        Assert.Equal(unknown, Assert.Single(result.SkippedVideoIds));
        Assert.Single(progress.Messages, message => message.Contains($"skipped {unknown}:", StringComparison.Ordinal));
        var output = await ReadOutputAsync(videoId);
        Assert.Equal(3, output.Clips.Count);
    }

    private ContentKbOrchestrator CreateOrchestrator(ILlmDistillationService distiller)
        => new(
            _sources,
            _videos,
            _index,
            new ContentRevisionPublisher(_videos, _index),
            new ThrowingBlockedVideoStore(),
            new FakeContentHarvestRunStore(),
            new FakeLlmSpendLedger(),
            new ThrowingWhisperSpendLedger(),
            distiller,
            new ThrowingYouTubeChannelVideoLister(),
            new ThrowingTranscriptSource(),
            new ThrowingFfmpegAudioChunker(),
            () => DateTimeOffset.UtcNow,
            new ContentKbOrchestratorOptions { ArtifactRoot = ArtifactRoot });

    private Task<long> InsertSourceAsync(string keyType = ContentSourceType.Youtube)
        => _sources.InsertSourceAsync(keyType, keyType, keyType, $"https://example.test/{keyType}");

    private async Task<long> InsertVideoAsync(
        long sourceId,
        string key,
        string bracketTag,
        string status,
        string keyType = ContentSourceType.Youtube,
        string? transcript = Transcript)
    {
        var isYoutube = keyType == ContentSourceType.Youtube;
        var videoId = await _videos.InsertVideoAsync(
            sourceId,
            isYoutube ? key : null,
            isYoutube ? null : key,
            "Test item",
            isYoutube ? $"https://www.youtube.com/watch?v={key}" : $"https://example.test/{key}",
            publishedUtc: null,
            transcriptStatus: transcript is null ? TranscriptStatus.Pending : TranscriptStatus.Captions);
        if (transcript is not null)
        {
            await _videos.InsertTranscriptAsync(videoId, TranscriptStatus.Captions, transcript);
        }

        await _videos.InsertSummaryAsync(videoId, "Old summary");
        await _videos.InsertClipAsync(videoId, 12, "Old clip", 0);
        await _videos.InsertTagAsync(videoId, ContentTagDimension.Bracket, bracketTag);
        await _videos.SetDistillStatusAsync(videoId, status);
        return videoId;
    }

    private async Task AssertOldOutputAsync(long videoId, string bracketTag)
    {
        var output = await ReadOutputAsync(videoId);
        Assert.Equal("Old summary", Assert.Single(output.Summaries));
        Assert.Equal((12, "Old clip", 0), Assert.Single(output.Clips));
        Assert.Equal((ContentTagDimension.Bracket, bracketTag), Assert.Single(output.Tags));
    }

    private async Task<StoredOutput> ReadOutputAsync(long videoId)
    {
        await using var connection = new SqliteConnection($"Data Source={_databasePath}");
        await connection.OpenAsync();
        var parameters = new { videoId };
        var summaries = await connection.QueryAsync<string>(
            "SELECT body FROM content_summaries WHERE video_id = @videoId", parameters);
        var clips = await connection.QueryAsync<(int TimestampS, string Excerpt, int SortOrder)>(
            "SELECT timestamp_s, excerpt, sort_order FROM content_clips WHERE video_id = @videoId ORDER BY sort_order", parameters);
        var tags = await connection.QueryAsync<(string Dimension, string TagValue)>(
            "SELECT dimension, tag_value FROM content_tags WHERE video_id = @videoId ORDER BY dimension, tag_value", parameters);
        return new StoredOutput(summaries.ToArray(), clips.ToArray(), tags.ToArray());
    }

    private sealed record StoredOutput(
        IReadOnlyList<string> Summaries,
        IReadOnlyList<(int TimestampS, string Excerpt, int SortOrder)> Clips,
        IReadOnlyList<(string Dimension, string TagValue)> Tags);

    private sealed class CancellingClipList(CancellationTokenSource cancellation)
        : IReadOnlyList<(int TimestampS, string Excerpt, int SortOrder)>
    {
        public int Count => 2;

        public (int TimestampS, string Excerpt, int SortOrder) this[int index] => index switch
        {
            0 => (15, "First replacement clip", 0),
            1 => (30, "Second replacement clip", 1),
            _ => throw new ArgumentOutOfRangeException(nameof(index)),
        };

        public IEnumerator<(int TimestampS, string Excerpt, int SortOrder)> GetEnumerator()
        {
            yield return this[0];
            // Why: The store has already deleted the old output and inserted the first clip.
            cancellation.Cancel();
            yield return this[1];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class RecordingDistillOrchestrator(IDistillOrchestrator inner, Action? afterItem = null) : IDistillOrchestrator
    {
        public List<(string KeyType, string Key)> Keys { get; } = [];

        public async Task<RedistillItemResult> RedistillItemAsync(
            string keyType,
            string key,
            bool isSubscriptionProvider,
            IOrchestratorProgress? progress = null,
            CancellationToken cancellationToken = default)
        {
            Keys.Add((keyType, key));
            var outcome = await inner.RedistillItemAsync(keyType, key, isSubscriptionProvider, progress, cancellationToken);
            afterItem?.Invoke();
            return outcome;
        }

        public Task<DistillResult> DistillAsync(
            int limit,
            bool dryRun,
            bool isSubscriptionProvider,
            bool redistill = false,
            IReadOnlyList<string>? videoIds = null,
            IOrchestratorProgress? progress = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class CountingDistillationService : ILlmDistillationService
    {
        private readonly ConfigurableDistillationService _inner = new(clipCount: 3);

        public int Calls { get; private set; }

        public Task<ClassificationResult> ClassifyAsync(string transcript, CancellationToken cancellationToken = default)
        {
            Calls++;
            return _inner.ClassifyAsync(transcript, cancellationToken);
        }

        public Task<CombinedExtractionResult> ExtractCombinedAsync(string transcript, CancellationToken cancellationToken = default)
        {
            Calls++;
            return _inner.ExtractCombinedAsync(transcript, cancellationToken);
        }

        public Task<SummaryResult> SummarizeAsync(string transcript, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<PrinciplesResult> ExtractPrinciplesAsync(string transcript, CancellationToken cancellationToken = default)
            => Task.FromResult(new PrinciplesResult([], new TokenUsage(0, 0)));

        public Task<ClipsResult> ExtractClipsAsync(string transcript, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<TagsResult> InferTagsAsync(string transcript, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
