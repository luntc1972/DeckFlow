using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DeckFlow.Core.Tests;

/// <summary>
/// Verifies content-only upserts preserve the awaiting-confirm marker.
/// </summary>
public sealed class ContentSiteIndexStoreAwaitingConfirmSetClearTests : IDisposable
{
    private static void ClearPool(string path) => SqliteConnection.ClearPool(new SqliteConnection($"Data Source={Path.GetFullPath(path)}"));
    private readonly string _dbPath;
    private readonly ContentSiteIndexStore _store;

    public ContentSiteIndexStoreAwaitingConfirmSetClearTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"content-site-index-awaitingconfirm-setclear-{Guid.NewGuid():N}.db");
        _store = new ContentSiteIndexStore(_dbPath);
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
    public async Task UpsertContentColumnsOnlyAsync_PreservesExistingAwaitingConfirmStamp()
    {
        await _store.UpsertContentColumnsOnlyAsync(CreateYoutubeRow("yt-awaiting-preserve"));
        var whenUtc = DateTimeOffset.Parse("2026-07-07T21:00:00Z");
        await using var connection = new SqliteConnection($"Data Source={Path.GetFullPath(_dbPath)}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE content_site_index SET awaiting_confirm_utc = @when WHERE youtube_video_id = @video";
        command.Parameters.AddWithValue("@when", whenUtc.ToString("O"));
        command.Parameters.AddWithValue("@video", "yt-awaiting-preserve");
        Assert.Equal(1, await command.ExecuteNonQueryAsync());

        // A later re-distill re-upsert (content-only) must not clear the marker — the marker is
        // owned by operator state, not by content upserts.
        await _store.UpsertContentColumnsOnlyAsync(CreateYoutubeRow(
            "yt-awaiting-preserve",
            title: "Updated after distill"));

        var row = await _store.GetByNaturalKeyAsync(ContentSourceType.Youtube, "yt-awaiting-preserve");
        Assert.NotNull(row);
        Assert.Equal("Updated after distill", row!.Title);
        Assert.Equal(whenUtc, row.AwaitingConfirmUtc);
    }

    // ── Throwing default interface methods (non-implementing double) ────────

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static ContentSiteIndexRow CreateYoutubeRow(string youtubeVideoId, string? title = null)
        => new()
        {
            Id = 0,
            Source = "The Command Zone",
            Title = title ?? $"Video {youtubeVideoId}",
            VideoUrl = $"https://www.youtube.com/watch?v={youtubeVideoId}",
            ArtifactPath = $"content-kb/command-zone/{youtubeVideoId}.md",
            PublishedUtc = DateTimeOffset.Parse("2026-05-26T12:00:00Z"),
            IndexedUtc = DateTimeOffset.Parse("2026-05-26T13:00:00Z"),
            ArchetypeTags = new[] { "combo" },
            BracketTags = new[] { "cEDH" },
            CardCategoryTags = new[] { "win-cons" },
            YoutubeVideoId = youtubeVideoId,
            RssGuid = null,
            ApprovalStatus = "approved",
        };

}
