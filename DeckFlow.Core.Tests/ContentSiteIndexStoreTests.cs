using System.IO;
using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DeckFlow.Core.Tests;

/// <summary>
/// Integration tests for <see cref="ContentSiteIndexStore"/> using a temporary SQLite site-index database.
/// </summary>
public sealed class ContentSiteIndexStoreTests : IDisposable
{
    private static void ClearPool(string path) => SqliteConnection.ClearPool(new SqliteConnection($"Data Source={Path.GetFullPath(path)}"));
    private readonly string _dbPath;
    private readonly ContentSiteIndexStore _store;

    public ContentSiteIndexStoreTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"content-site-index-test-{Guid.NewGuid():N}.db");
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MarkExportedAsync_LaterExport_HidesOmittedRows(bool includeOther)
    {
        await _store.UpsertRowAsync(CreateYoutubeRow("first"));
        await _store.UpsertRowAsync(CreateYoutubeRow("other"));
        await _store.SetApprovalStatusAsync(ContentSourceType.Youtube, "first", "approved");
        await _store.SetApprovalStatusAsync(ContentSourceType.Youtube, "other", "approved");
        var stamp = DateTimeOffset.Parse("2026-06-01T00:00:00Z");
        await _store.MarkExportedAsync([(ContentSourceType.Youtube, "first")], stamp);
        await _store.SetApprovalStatusAsync(ContentSourceType.Youtube, "first", "rejected");
        if (!includeOther)
        {
            await _store.SetApprovalStatusAsync(ContentSourceType.Youtube, "other", "rejected");
        }

        var approved = await _store.GetApprovedRowsAsync();
        await _store.MarkExportedAsync(approved.Select(row => (ContentSourceType.Youtube, row.YoutubeVideoId!)).ToArray(), stamp.AddDays(1));
        var first = (await _store.GetByNaturalKeyAsync(ContentSourceType.Youtube, "first"))!;
        var other = (await _store.GetByNaturalKeyAsync(ContentSourceType.Youtube, "other"))!;
        var deriver = new PublishStateDeriver();
        Assert.Equal(stamp, first.PushedToProdUtc);
        Assert.Equal(PublishState.PushedHidden, deriver.Derive(first.PushedToProdUtc, first.IsVisible, first.IndexedUtc));
        Assert.Equal(includeOther ? PublishState.Published : PublishState.NeverPublished,
            deriver.Derive(other.PushedToProdUtc, other.IsVisible, other.IndexedUtc));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MarkExportedAsync_ExportAndOmission_PreserveHiddenFlag(bool isHidden)
    {
        await _store.UpsertRowAsync(CreateYoutubeRow("included") with { IsHidden = isHidden });
        await _store.UpsertRowAsync(CreateYoutubeRow("omitted") with { IsHidden = !isHidden });
        var stamp = DateTimeOffset.Parse("2026-06-01T00:00:00Z");
        await _store.MarkExportedAsync(
            [(ContentSourceType.Youtube, "included"), (ContentSourceType.Youtube, "omitted")], stamp);

        var affected = await _store.MarkExportedAsync([(ContentSourceType.Youtube, "included")], stamp.AddDays(1));

        var included = (await _store.GetByNaturalKeyAsync(ContentSourceType.Youtube, "included"))!;
        var omitted = (await _store.GetByNaturalKeyAsync(ContentSourceType.Youtube, "omitted"))!;
        Assert.Equal(1, affected);
        Assert.Equal(isHidden, included.IsHidden);
        Assert.Equal(!isHidden, omitted.IsHidden);
        Assert.True(included.IsVisible);
        Assert.False(omitted.IsVisible);
        Assert.Equal(stamp.AddDays(1), included.PushedToProdUtc);
        Assert.Equal(stamp, omitted.PushedToProdUtc);
    }

    [Fact]
    public async Task MarkExportedAsync_SecondStampFails_RollsBackResetAndFirstStamp()
    {
        await _store.UpsertRowAsync(CreateYoutubeRow("first"));
        await _store.UpsertRowAsync(CreateYoutubeRow("omitted"));
        await _store.UpsertRowAsync(CreateYoutubeRow("fail"));
        var stamp = DateTimeOffset.Parse("2026-06-01T00:00:00Z");
        await _store.MarkExportedAsync(
            [(ContentSourceType.Youtube, "first"), (ContentSourceType.Youtube, "omitted")], stamp);
        await using (var connection = new SqliteConnection($"Data Source={_dbPath}"))
        {
            await connection.OpenAsync();
            using var command = connection.CreateCommand();
            // Fail only the second stamp, after the reset and first stamp have executed.
            command.CommandText = """
                CREATE TRIGGER fail_second_export_stamp
                BEFORE UPDATE OF pushed_to_prod_utc ON content_site_index
                WHEN NEW.natural_key_value = 'fail'
                BEGIN
                    SELECT RAISE(ABORT, 'simulated export stamp failure');
                END;
                """;
            await command.ExecuteNonQueryAsync();
        }

        var error = await Assert.ThrowsAsync<SqliteException>(() => _store.MarkExportedAsync(
            [(ContentSourceType.Youtube, "first"), (ContentSourceType.Youtube, "fail")], stamp.AddDays(1)));

        Assert.Contains("simulated export stamp failure", error.Message);
        var first = (await _store.GetByNaturalKeyAsync(ContentSourceType.Youtube, "first"))!;
        var omitted = (await _store.GetByNaturalKeyAsync(ContentSourceType.Youtube, "omitted"))!;
        var failed = (await _store.GetByNaturalKeyAsync(ContentSourceType.Youtube, "fail"))!;
        Assert.Equal(stamp, first.PushedToProdUtc);
        Assert.True(first.IsVisible);
        Assert.Equal(stamp, omitted.PushedToProdUtc);
        Assert.True(omitted.IsVisible);
        Assert.Null(failed.PushedToProdUtc);
    }

    [Fact]
    public async Task MarkExportedAsync_EmptyKeys_HidesEveryPreviouslyExportedRow()
    {
        await _store.UpsertRowAsync(CreateYoutubeRow("first"));
        await _store.UpsertRowAsync(CreateRssRow("other") with { IsHidden = true });
        await _store.UpsertRowAsync(CreateYoutubeRow("never-exported"));
        var stamp = DateTimeOffset.Parse("2026-06-01T00:00:00Z");
        await _store.MarkExportedAsync(
            [(ContentSourceType.Youtube, "first"), (ContentSourceType.Podcast, "other")], stamp);

        var affected = await _store.MarkExportedAsync([], stamp.AddDays(1));

        var first = (await _store.GetByNaturalKeyAsync(ContentSourceType.Youtube, "first"))!;
        var other = (await _store.GetByNaturalKeyAsync(ContentSourceType.Podcast, "other"))!;
        var neverExported = (await _store.GetByNaturalKeyAsync(ContentSourceType.Youtube, "never-exported"))!;
        Assert.Equal(0, affected);
        Assert.False(first.IsVisible);
        Assert.False(other.IsVisible);
        Assert.Equal(stamp, first.PushedToProdUtc);
        Assert.Equal(stamp, other.PushedToProdUtc);
        Assert.True(other.IsHidden);
        Assert.False(neverExported.IsVisible);
        Assert.Null(neverExported.PushedToProdUtc);
    }

    [Fact]
    public async Task EnsureSchemaAsync_IsIdempotent()
    {
        await _store.EnsureSchemaAsync();
        await _store.EnsureSchemaAsync();
    }

    [Fact]
    public async Task UpsertRowAsync_ThenGetByNaturalKey_RoundTripsRowsAndTags()
    {
        await _store.UpsertRowAsync(CreateYoutubeRow("yt-round-trip"));
        await _store.UpsertRowAsync(CreateRssRow("rss-round-trip"));

        var youtube = await _store.GetByNaturalKeyAsync(ContentSourceType.Youtube, "yt-round-trip");
        var rss = await _store.GetByNaturalKeyAsync(ContentSourceType.Podcast, "rss-round-trip");

        Assert.NotNull(youtube);
        Assert.True(youtube!.Id > 0);
        Assert.Equal("Example Channel", youtube.Source);
        Assert.Equal("Video yt-round-trip", youtube.Title);
        Assert.Equal("content-kb/example-channel/yt-round-trip.md", youtube.ArtifactPath);
        Assert.Equal(new[] { "combo", "control" }, youtube.ArchetypeTags);
        Assert.Equal(new[] { "cEDH", "Optimized" }, youtube.BracketTags);
        Assert.Equal(new[] { "win-cons", "counter" }, youtube.CardCategoryTags);
        Assert.Equal("yt-round-trip", youtube.YoutubeVideoId);
        Assert.Null(youtube.RssGuid);

        Assert.NotNull(rss);
        Assert.True(rss!.Id > 0);
        Assert.Equal("Episode rss-round-trip", rss.Title);
        Assert.Null(rss.YoutubeVideoId);
        Assert.Equal("rss-round-trip", rss.RssGuid);
    }

    [Fact]
    public async Task UpsertRowAsync_ReupsertOnSameNaturalKey_UpdatesWithoutDuplicating()
    {
        await _store.UpsertRowAsync(CreateYoutubeRow("yt-update", title: "Original title"));
        await _store.UpsertRowAsync(CreateYoutubeRow(
            "yt-update",
            title: "Updated title",
            artifactPath: "content-kb/example-channel/yt-update-v2.md",
            archetypeTags: new[] { "stax" }));

        var row = await _store.GetByNaturalKeyAsync(ContentSourceType.Youtube, "yt-update");
        var count = await CountRowsByNaturalKeyAsync(ContentSourceType.Youtube, "yt-update");

        Assert.NotNull(row);
        Assert.Equal("Updated title", row!.Title);
        Assert.Equal("content-kb/example-channel/yt-update-v2.md", row.ArtifactPath);
        Assert.Equal(new[] { "stax" }, row.ArchetypeTags);
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task UpsertRowAsync_RejectsAbsoluteAndTraversalArtifactPaths()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _store.UpsertRowAsync(
            CreateYoutubeRow("yt-absolute", artifactPath: "/etc/passwd")));

        await Assert.ThrowsAsync<ArgumentException>(() => _store.UpsertRowAsync(
            CreateYoutubeRow("yt-traversal", artifactPath: "content-kb/../../secret.md")));
    }

    [Fact]
    public async Task UpsertRowAsync_RejectsMissingOrAmbiguousNaturalKey()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _store.UpsertRowAsync(
            CreateYoutubeRow("yt-missing") with { YoutubeVideoId = null }));

        await Assert.ThrowsAsync<ArgumentException>(() => _store.UpsertRowAsync(
            CreateYoutubeRow("yt-both") with { RssGuid = "rss-both" }));
    }

    [Fact]
    public void ContentSiteIndexRow_PinId_ReturnsNaturalKey()
    {
        var youtube = CreateYoutubeRow("yt-pin");
        var rss = CreateRssRow("rss-pin");

        Assert.Equal("yt-pin", youtube.PinId);
        Assert.Equal("rss-pin", rss.PinId);
    }

    private async Task<int> CountRowsByNaturalKeyAsync(string naturalKeyType, string naturalKeyValue)
    {
        await using var connection = await RelationalDatabaseConnection
            .FromSqlitePath(_dbPath)
            .OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*)
              FROM content_site_index
             WHERE natural_key_type = @naturalKeyType
               AND natural_key_value = @naturalKeyValue;
            """;
        RelationalDatabaseConnection.AddParameter(command, "@naturalKeyType", naturalKeyType);
        RelationalDatabaseConnection.AddParameter(command, "@naturalKeyValue", naturalKeyValue);

        var count = await command.ExecuteScalarAsync();
        return Convert.ToInt32(count);
    }

    private static ContentSiteIndexRow CreateYoutubeRow(
        string youtubeVideoId,
        string? title = null,
        string? artifactPath = null,
        IReadOnlyList<string>? archetypeTags = null)
        => new()
        {
            Id = 0,
            Source = "Example Channel",
            Title = title ?? $"Video {youtubeVideoId}",
            VideoUrl = $"https://www.youtube.com/watch?v={youtubeVideoId}",
            ArtifactPath = artifactPath ?? $"content-kb/example-channel/{youtubeVideoId}.md",
            PublishedUtc = DateTimeOffset.Parse("2026-05-26T12:00:00Z"),
            IndexedUtc = DateTimeOffset.Parse("2026-05-26T13:00:00Z"),
            ArchetypeTags = archetypeTags ?? new[] { "combo", "control" },
            BracketTags = new[] { "cEDH", "Optimized" },
            CardCategoryTags = new[] { "win-cons", "counter" },
            YoutubeVideoId = youtubeVideoId,
            RssGuid = null
        };

    private static ContentSiteIndexRow CreateRssRow(string rssGuid)
        => new()
        {
            Id = 0,
            Source = "Podcast Source",
            Title = $"Episode {rssGuid}",
            VideoUrl = $"https://example.test/podcast/{rssGuid}",
            ArtifactPath = $"content-kb/podcast-source/{rssGuid}.md",
            PublishedUtc = null,
            IndexedUtc = DateTimeOffset.Parse("2026-05-26T13:00:00Z"),
            ArchetypeTags = Array.Empty<string>(),
            BracketTags = new[] { "Bracket 4" },
            CardCategoryTags = new[] { "mana" },
            YoutubeVideoId = null,
            RssGuid = rssGuid
        };
}
