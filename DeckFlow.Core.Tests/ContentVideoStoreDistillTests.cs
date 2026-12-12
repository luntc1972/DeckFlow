using System.IO;
using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DeckFlow.Core.Tests;

/// <summary>
/// Integration tests for Content KB distillation helper methods on <see cref="ContentVideoStore"/>.
/// </summary>
public sealed class ContentVideoStoreDistillTests : IDisposable
{
    private static void ClearPool(string path) => SqliteConnection.ClearPool(new SqliteConnection($"Data Source={Path.GetFullPath(path)}"));
    private readonly string _dbPath;
    private readonly ContentSourceStore _sourceStore;
    private readonly ContentVideoStore _videoStore;

    public ContentVideoStoreDistillTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"content-video-distill-{Guid.NewGuid():N}.db");
        _sourceStore = new ContentSourceStore(_dbPath);
        _videoStore = new ContentVideoStore(_dbPath);
    }

    public void Dispose()
    {
        if (File.Exists(_dbPath))
        {
            ClearPool(_dbPath);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            File.Delete(_dbPath);
        }
    }

    [Fact]
    public async Task ListVideosPendingDistillAsync_IsScopedToSingleSource()
    {
        var sourceA = await InsertSourceAsync("source-a");
        var sourceB = await InsertSourceAsync("source-b");
        var disabledSource = await InsertSourceAsync("disabled-source");
        await _sourceStore.SetEnabledAsync(disabledSource, false);

        var sourceAVideo = await InsertVideoWithTranscriptAsync(sourceA, "video-a", TranscriptStatus.Captions);
        var sourceBVideo = await InsertVideoWithTranscriptAsync(sourceB, "video-b", TranscriptStatus.Captions);
        var disabledVideo = await InsertVideoWithTranscriptAsync(disabledSource, "disabled-video", TranscriptStatus.Captions);
        await InsertVideoWithTranscriptAsync(sourceA, "pending-video", TranscriptStatus.Pending);
        await InsertVideoWithoutTranscriptAsync(sourceA, "captions-without-transcript", TranscriptStatus.Captions);

        var sourceAPending = await _videoStore.ListVideosPendingDistillAsync(sourceA);
        var sourceBPending = await _videoStore.ListVideosPendingDistillAsync(sourceB);
        var disabledPending = await _videoStore.ListVideosPendingDistillAsync(disabledSource);

        Assert.Equal(sourceAVideo, Assert.Single(sourceAPending).Id);
        Assert.Equal(sourceBVideo, Assert.Single(sourceBPending).Id);
        Assert.Equal(disabledVideo, Assert.Single(disabledPending).Id);
    }

    [Fact]
    public async Task ListVideosPendingDistillAsync_ExcludesAlreadyDistilledButKeepsRetriable()
    {
        var sourceId = await InsertSourceAsync("pending-exclusion-source");

        // Distilled: has captions + transcript, but a successful distill wrote distill_status='distilled'.
        // Must NOT appear in pending — this is the bug (distilled/approved/published videos lingered).
        var distilledVideo = await InsertVideoWithTranscriptAsync(sourceId, "distilled-video", TranscriptStatus.Captions);
        await _videoStore.SetDistillStatusAsync(distilledVideo, "distilled");

        // Failed and skipped-over-cap are retriable — they MUST remain pending so the operator can re-run.
        var failedVideo = await InsertVideoWithTranscriptAsync(sourceId, "failed-video", TranscriptStatus.Captions);
        await _videoStore.SetDistillStatusAsync(failedVideo, "failed");
        var overCapVideo = await InsertVideoWithTranscriptAsync(sourceId, "over-cap-video", TranscriptStatus.Captions);
        await _videoStore.SetDistillStatusAsync(overCapVideo, "skipped_over_cap");

        // Filtered (LLM judged not KB-worthy) has no site_index row and is intentionally left pending
        // so the operator can re-attempt; only 'distilled' is excluded.
        var filteredVideo = await InsertVideoWithTranscriptAsync(sourceId, "filtered-video", TranscriptStatus.Captions);
        await _videoStore.SetDistillStatusAsync(filteredVideo, "filtered");

        // Never distilled at all — plain pending.
        var freshVideo = await InsertVideoWithTranscriptAsync(sourceId, "fresh-video", TranscriptStatus.Captions);

        var pending = await _videoStore.ListVideosPendingDistillAsync(sourceId);
        var pendingIds = pending.Select(v => v.Id).ToHashSet();

        Assert.DoesNotContain(distilledVideo, pendingIds);
        Assert.Contains(failedVideo, pendingIds);
        Assert.Contains(overCapVideo, pendingIds);
        Assert.Contains(filteredVideo, pendingIds);
        Assert.Contains(freshVideo, pendingIds);
    }

    [Fact]
    public async Task ListPendingDistillDisplayAsync_SurfacesFilteredDistillStatus()
    {
        var sourceId = await InsertSourceAsync("pending-status-source");
        var filteredVideo = await InsertVideoWithTranscriptAsync(sourceId, "filtered-status-pending-video", TranscriptStatus.Captions);
        var freshVideo = await InsertVideoWithTranscriptAsync(sourceId, "fresh-status-pending-video", TranscriptStatus.Captions);
        var distilledVideoId = await InsertVideoWithTranscriptAsync(sourceId, "distilled-status-pending-video", TranscriptStatus.Captions);

        await _videoStore.SetDistillStatusAsync(filteredVideo, "filtered");
        await _videoStore.SetDistillStatusAsync(distilledVideoId, "distilled");

        var pending = await _videoStore.ListPendingDistillDisplayAsync(sourceId);
        var filtered = Assert.Single(pending, video => video.YoutubeVideoId == "filtered-status-pending-video");
        var fresh = Assert.Single(pending, video => video.YoutubeVideoId == "fresh-status-pending-video");

        Assert.Equal("filtered", filtered.DistillStatus);
        Assert.Null(fresh.DistillStatus);
        Assert.DoesNotContain(pending, video => video.YoutubeVideoId == "distilled-status-pending-video");
    }

    [Fact]
    public async Task DistillStatusAsync_RoundTripsAndUpsertsPerVideoStatus()
    {
        var sourceId = await InsertSourceAsync("distill-status-source");
        var videoId = await InsertVideoWithTranscriptAsync(sourceId, "distill-status-video", TranscriptStatus.Captions);

        Assert.Null(await _videoStore.GetDistillStatusAsync(videoId));

        await _videoStore.SetDistillStatusAsync(videoId, "distilled");

        Assert.Equal("distilled", await _videoStore.GetDistillStatusAsync(videoId));
        Assert.Equal(1, await CountDistillStatusRowsAsync(videoId));

        await _videoStore.SetDistillStatusAsync(videoId, "failed");

        Assert.Equal("failed", await _videoStore.GetDistillStatusAsync(videoId));
        Assert.Equal(1, await CountDistillStatusRowsAsync(videoId));
        await Assert.ThrowsAsync<ArgumentException>(() => _videoStore.SetDistillStatusAsync(videoId, "not-a-distill-status"));
    }

    [Fact]
    public async Task DistillStatusAsync_RoundTripsReasonAndClearsItOnSuccess()
    {
        var sourceId = await InsertSourceAsync("distill-reason-source");
        var videoId = await InsertVideoWithTranscriptAsync(sourceId, "reason-video", TranscriptStatus.Captions);
        const string reason = "clip extraction failed";
        await _videoStore.SetDistillStatusAsync(videoId, "failed", reason, CancellationToken.None);

        var row = Assert.Single(await _videoStore.ListPendingDistillDisplayAsync(sourceId));
        Assert.Equal("failed", row.DistillStatus);
        Assert.Equal(reason, row.DistillReason);

        await _videoStore.SetDistillStatusAsync(videoId, "distilled");
        await using var connection = new SqliteConnection($"Data Source={_dbPath}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT reason FROM content_distill_status WHERE video_id = $videoId";
        command.Parameters.AddWithValue("$videoId", videoId);
        Assert.Equal(DBNull.Value, await command.ExecuteScalarAsync());
    }

    [Theory]
    [InlineData("bad\u0000reason\r\nline two", "badreason line two")]
    [InlineData("\u0000 \t", null)]
    public async Task DistillStatusAsync_NormalizesReason(string reason, string? expectedReason)
    {
        var sourceId = await InsertSourceAsync("distill-normalized-reason-source");
        var videoId = await InsertVideoWithTranscriptAsync(sourceId, "normalized-reason-video", TranscriptStatus.Captions);

        await _videoStore.SetDistillStatusAsync(videoId, "failed", reason, CancellationToken.None);

        var row = Assert.Single(await _videoStore.ListPendingDistillDisplayAsync(sourceId));
        Assert.Equal("failed", row.DistillStatus);
        Assert.Equal(expectedReason, row.DistillReason);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DistillStatusAsync_UpgradesExistingTableWithoutReason(bool allowsFiltered)
    {
        var sourceId = await InsertSourceAsync("distill-legacy-source");
        var videoId = await InsertVideoWithTranscriptAsync(sourceId, "legacy-reason-video", TranscriptStatus.Captions);
        await using var connection = new SqliteConnection($"Data Source={_dbPath}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        var statuses = allowsFiltered ? "'distilled','skipped_over_cap','failed','filtered'" : "'distilled','skipped_over_cap','failed'";
        command.CommandText = $"""
            DROP TABLE content_distill_status;
            CREATE TABLE content_distill_status (
              video_id INTEGER PRIMARY KEY REFERENCES content_videos(id) ON DELETE CASCADE,
              status TEXT NOT NULL CHECK (status IN ({statuses})),
              updated_utc TEXT NOT NULL DEFAULT (datetime('now'))
            );
            INSERT INTO content_distill_status (video_id, status, updated_utc)
            VALUES ($videoId, 'failed', '2026-06-15 00:00:00');
            """;
        command.Parameters.AddWithValue("$videoId", videoId);
        await command.ExecuteNonQueryAsync();

        var reopened = new ContentVideoStore(_dbPath);
        Assert.Equal("failed", await reopened.GetDistillStatusAsync(videoId));
        command.CommandText = "SELECT reason, updated_utc FROM content_distill_status WHERE video_id = $videoId";
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.True(reader.IsDBNull(0));
        Assert.Equal("2026-06-15 00:00:00", reader.GetString(1));
    }

    [Fact]
    public async Task DistillStatusAsync_FilteredStatus_IsAccepted()
    {
        var sourceId = await InsertSourceAsync("filtered-status-source");
        var videoId = await InsertVideoWithTranscriptAsync(sourceId, "filtered-status-video", TranscriptStatus.Captions);

        await _videoStore.SetDistillStatusAsync(videoId, "filtered");

        Assert.Equal("filtered", await _videoStore.GetDistillStatusAsync(videoId));
        Assert.Equal(1, await CountDistillStatusRowsAsync(videoId));
    }

    [Fact]
    public async Task GetLatestTranscriptAsync_ReturnsMostRecentTranscriptBody()
    {
        var sourceId = await InsertSourceAsync("latest-transcript-source");
        var videoId = await InsertVideoWithoutTranscriptAsync(sourceId, "latest-transcript-video", TranscriptStatus.Whisper);
        await _videoStore.InsertTranscriptAsync(videoId, TranscriptSource.Captions, "older transcript");
        await _videoStore.InsertTranscriptAsync(videoId, TranscriptSource.Whisper, "newer transcript");

        var transcript = await _videoStore.GetLatestTranscriptAsync(videoId);

        Assert.NotNull(transcript);
        Assert.Equal("newer transcript", transcript!.Body);
        Assert.Equal(TranscriptSource.Whisper, transcript.Source);
    }

    [Fact]
    public async Task ClearDistillOutputAsync_RemovesPriorSummaryClipAndTagRowsOnly()
    {
        var sourceId = await InsertSourceAsync("clear-output-source");
        var videoId = await InsertVideoWithTranscriptAsync(sourceId, "clear-output-video", TranscriptStatus.Captions);
        await _videoStore.InsertSummaryAsync(videoId, "summary");
        await _videoStore.InsertClipAsync(videoId, 42, "clip", 1);
        await _videoStore.InsertTagAsync(videoId, ContentTagDimension.Archetype, "combo");
        await _videoStore.SetDistillStatusAsync(videoId, "failed");

        await _videoStore.ClearDistillOutputAsync(videoId);

        Assert.Equal(1, await _videoStore.CountTranscriptsByVideoAsync(videoId));
        Assert.Equal(0, await _videoStore.CountSummariesByVideoAsync(videoId));
        Assert.Equal(0, await _videoStore.CountClipsByVideoAsync(videoId));
        Assert.Equal(0, await _videoStore.CountTagsByVideoAsync(videoId));
        Assert.Equal("failed", await _videoStore.GetDistillStatusAsync(videoId));
    }

    private async Task<long> InsertSourceAsync(string slug)
        => await _sourceStore.InsertSourceAsync(
            slug,
            $"Source {slug}",
            ContentSourceType.Youtube,
            $"https://example.test/{slug}");

    private async Task<long> InsertVideoWithTranscriptAsync(long sourceId, string youtubeVideoId, string transcriptStatus)
    {
        var videoId = await InsertVideoWithoutTranscriptAsync(sourceId, youtubeVideoId, transcriptStatus);
        await _videoStore.InsertTranscriptAsync(videoId, TranscriptSource.Captions, $"Transcript for {youtubeVideoId}.");
        return videoId;
    }

    private async Task<long> InsertVideoWithoutTranscriptAsync(long sourceId, string youtubeVideoId, string transcriptStatus)
        => await _videoStore.InsertVideoAsync(
            sourceId,
            youtubeVideoId,
            null,
            $"Video {youtubeVideoId}",
            $"https://www.youtube.com/watch?v={youtubeVideoId}",
            DateTimeOffset.Parse("2026-05-26T12:00:00Z"),
            transcriptStatus);

    private async Task<int> CountDistillStatusRowsAsync(long videoId)
    {
        await using var connection = await RelationalDatabaseConnection
            .FromSqlitePath(_dbPath)
            .OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*)
              FROM content_distill_status
             WHERE video_id = @videoId;
            """;
        RelationalDatabaseConnection.AddParameter(command, "@videoId", videoId);

        var count = await command.ExecuteScalarAsync();
        return Convert.ToInt32(count);
    }
}
