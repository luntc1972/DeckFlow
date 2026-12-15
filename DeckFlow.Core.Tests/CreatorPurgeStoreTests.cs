using System.IO;
using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Knowledge.StatedRulesExtraction;
using DeckFlow.Core.Models;
using Microsoft.Data.Sqlite;

namespace DeckFlow.Core.Tests;

public sealed class CreatorPurgeStoreTests : IDisposable
{
    private static readonly CreatorIdentity Target = new(
        "elk-canon",
        [],
        ["3/3 Elk"],
        ["3-3-elk-old"]);
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"creator-purge-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        if (File.Exists(_dbPath))
        {
            SqliteConnection.ClearPool(new SqliteConnection($"Data Source={Path.GetFullPath(_dbPath)}"));
            GC.Collect();
            GC.WaitForPendingFinalizers();
            File.Delete(_dbPath);
        }
    }

    [Fact]
    public async Task ContentVideoStore_DeleteByCreatorAsync_RemovesTargetVideosAndClipsOnly()
    {
        var sourceStore = new ContentSourceStore(_dbPath);
        var videoStore = new ContentVideoStore(_dbPath);
        var targetSourceId = await sourceStore.InsertSourceAsync("elk-canon", "3/3 Elk", "youtube_channel", "https://example.test/elk");
        var controlSourceId = await sourceStore.InsertSourceAsync("control-canon", "Control Person", "youtube_channel", "https://example.test/control");
        var targetVideoId = await videoStore.InsertVideoAsync(targetSourceId, "elk-video", null, "Elk", "https://example.test/elk-video", null, TranscriptStatus.Pending);
        var controlVideoId = await videoStore.InsertVideoAsync(controlSourceId, "control-video", null, "Control", "https://example.test/control-video", null, TranscriptStatus.Pending);
        await videoStore.InsertClipAsync(targetVideoId, 10, "first elk clip", 1);
        await videoStore.InsertClipAsync(targetVideoId, 20, "second elk clip", 2);
        await videoStore.InsertClipAsync(controlVideoId, 10, "control clip", 1);

        var deleted = await videoStore.DeleteByCreatorAsync(Target with { SourceIds = [targetSourceId] });

        Assert.Equal(3, deleted);
        Assert.Null(await videoStore.GetVideoByYoutubeIdAsync(targetSourceId, "elk-video"));
        Assert.Equal(0, await videoStore.CountClipsByVideoAsync(targetVideoId));
        Assert.NotNull(await videoStore.GetVideoByYoutubeIdAsync(controlSourceId, "control-video"));
        Assert.Equal(1, await videoStore.CountClipsByVideoAsync(controlVideoId));
    }

    [Fact]
    public async Task ContentVideoStore_DeleteByCreatorAsync_WhenVideoDeleteFails_RollsBackClips()
    {
        var sourceStore = new ContentSourceStore(_dbPath);
        var videoStore = new ContentVideoStore(_dbPath);
        var targetSourceId = await sourceStore.InsertSourceAsync("elk-canon", "3/3 Elk", "youtube_channel", "https://example.test/elk");
        var targetVideoId = await videoStore.InsertVideoAsync(targetSourceId, "elk-video", null, "Elk", "https://example.test/elk-video", null, TranscriptStatus.Pending);
        await videoStore.InsertClipAsync(targetVideoId, 10, "elk clip", 1);
        await using var connection = new SqliteConnection($"Data Source={Path.GetFullPath(_dbPath)}");
        await connection.OpenAsync();
        await using var trigger = connection.CreateCommand();
        trigger.CommandText = $"CREATE TRIGGER abort_target_video BEFORE DELETE ON content_videos WHEN OLD.id = {targetVideoId} BEGIN SELECT RAISE(ABORT, 'boom'); END;";
        await trigger.ExecuteNonQueryAsync();

        var exception = await Assert.ThrowsAsync<SqliteException>(() => videoStore.DeleteByCreatorAsync(Target with { SourceIds = [targetSourceId] }));

        Assert.Contains("boom", exception.Message, StringComparison.Ordinal);
        Assert.Equal(1, await videoStore.CountClipsByVideoAsync(targetVideoId));
    }

    [Fact]
    public async Task CreatorSourceStore_DeleteByCreatorAsync_RemovesSlugAndContentSourceMatchesOnly()
    {
        var sourceStore = new ContentSourceStore(_dbPath);
        var store = new CreatorSourceStore(_dbPath);
        var targetSourceId = await sourceStore.InsertSourceAsync("source-elk", "Source Elk", "youtube_channel", "https://example.test/source-elk");
        var controlSourceId = await sourceStore.InsertSourceAsync("source-control", "Source Control", "youtube_channel", "https://example.test/source-control");
        await store.AddAsync("Slug Match", "https://youtube.com/@slug-match");
        await store.AddAsync("Source Match", "https://youtube.com/@source-match");
        await store.AddAsync("3/3 Elk", "https://youtube.com/@display-match");
        await store.AddAsync("Control Person", "https://youtube.com/@control");
        var creators = await store.ListAsync();
        await store.LinkContentSourceAsync(creators.Single(row => row.DisplayName == "Slug Match").Id, controlSourceId, "elk-canon");
        await store.LinkContentSourceAsync(creators.Single(row => row.DisplayName == "Source Match").Id, targetSourceId, "other-slug");
        await store.LinkContentSourceAsync(creators.Single(row => row.DisplayName == "Control Person").Id, controlSourceId, "control-canon");

        var deleted = await store.DeleteByCreatorAsync(Target with { SourceIds = [targetSourceId] });
        var remaining = await store.ListAsync();

        Assert.Equal(3, deleted);
        Assert.Single(remaining);
        Assert.Equal("Control Person", remaining[0].DisplayName);
    }

    [Fact]
    public async Task CreatorStyleStatedRuleStore_DeleteByCreatorAsync_RemovesCanonicalAndHistoricalSlugsOnly()
    {
        var store = new CreatorStyleStatedRuleStore(_dbPath);
        await store.UpsertAsync(CreateRule(), "elk-canon");
        await store.UpsertAsync(CreateRule(), "3-3-elk-old");
        await store.UpsertAsync(CreateRule(), "control-canon");

        var deleted = await store.DeleteByCreatorAsync(Target);

        Assert.Equal(2, deleted);
        Assert.Empty(await store.GetBySlugAsync("elk-canon"));
        Assert.Empty(await store.GetBySlugAsync("3-3-elk-old"));
        Assert.Single(await store.GetBySlugAsync("control-canon"));
    }

    [Fact]
    public async Task CreatorStyleProfileStore_DeleteByCreatorAsync_RemovesCanonicalAndHistoricalSlugsOnly()
    {
        var store = new CreatorStyleProfileStore(_dbPath);
        await store.UpsertAsync(CreatorStyleProfileTestData.CreateFullProfile("elk-canon"));
        await store.UpsertAsync(CreatorStyleProfileTestData.CreateFullProfile("3-3-elk-old"));
        await store.UpsertAsync(CreatorStyleProfileTestData.CreateFullProfile("control-canon"));

        var deleted = await store.DeleteByCreatorAsync(Target);

        Assert.Equal(2, deleted);
        Assert.Null(await store.GetBySlugAsync("elk-canon"));
        Assert.Null(await store.GetBySlugAsync("3-3-elk-old"));
        Assert.NotNull(await store.GetBySlugAsync("control-canon"));
    }

    [Fact]
    public async Task CreatorDeckCacheStore_DeleteByCreatorAsync_RemovesCanonicalAndHistoricalSlugsOnly()
    {
        var store = new CreatorDeckCacheStore(_dbPath);
        await store.UpsertAsync(CreateDeckCacheEntry("elk-canon", "target-canonical"));
        await store.UpsertAsync(CreateDeckCacheEntry("3-3-elk-old", "target-historical"));
        await store.UpsertAsync(CreateDeckCacheEntry("control-canon", "control"));

        var deleted = await store.DeleteByCreatorAsync(Target);

        Assert.Equal(2, deleted);
        Assert.Empty(await store.GetByCreatorAsync("elk-canon"));
        Assert.Empty(await store.GetByCreatorAsync("3-3-elk-old"));
        Assert.Single(await store.GetByCreatorAsync("control-canon"));
    }

    [Fact]
    public async Task CreatorDeckCacheStore_DeleteByCreatorAsync_AlsoRemovesMemberships()
    {
        var store = new CreatorDeckCacheStore(_dbPath);
        var canonical = CreateDeckCacheEntry("elk-canon", "target-canonical") with { Platform = "moxfield" };
        var historical = CreateDeckCacheEntry("3-3-elk-old", "target-historical") with { Platform = "archidekt" };
        var control = CreateDeckCacheEntry("control-canon", "control") with { Platform = "moxfield" };
        Assert.True(await store.UpsertForAccountAsync(canonical, "alice"));
        Assert.True(await store.UpsertForAccountAsync(canonical, "bob"));
        Assert.True(await store.UpsertForAccountAsync(historical, "alice"));
        Assert.True(await store.UpsertForAccountAsync(control, "alice"));

        var deleted = await store.DeleteByCreatorAsync(Target);

        Assert.Equal(2, deleted);
        Assert.Empty(await store.GetByCreatorAsync(canonical.CreatorSlug));
        Assert.Empty(await store.GetByCreatorAsync(historical.CreatorSlug));
        Assert.Empty(await store.GetMembershipsAsync(canonical.CreatorSlug));
        Assert.Empty(await store.GetMembershipsAsync(historical.CreatorSlug));
        Assert.Equal(control.DeckId, Assert.Single(await store.GetMembershipsAsync(control.CreatorSlug)).DeckId);
    }

    [Fact]
    public async Task DeleteByCreatorAsync_RemovesAllCurationRows()
    {
        var store = new CreatorDeckCacheStore(_dbPath);
        foreach (var slug in new[] { "elk-canon", "3-3-elk-old", "control-canon" })
        {
            var deck = CreateDeckCacheEntry(slug, "d1") with { Platform = "moxfield" };
            Assert.True(await store.AddManualDeckAsync(slug, deck, "https://moxfield.com/decks/d1"));
            Assert.True(await store.SetIncludedOverrideAsync(slug, deck.DeckId, true));
            Assert.True(await store.ReplaceSkippedForAccountAsync(slug, "moxfield", "", [new CreatorSkippedDeck
            {
                DeckId = deck.DeckId,
                Platform = "moxfield",
                CardCount = 110,
                Reason = "oversized",
                SeenUtc = deck.CachedUtc
            }], merge: true));
            await store.ReplaceDeckMetricsAsync(slug, [new CreatorDeckMetricValue
            {
                DeckId = deck.DeckId,
                Platform = "moxfield",
                Metric = "ramp",
                Value = 4,
                MeasuredUtc = deck.CachedUtc
            }]);
        }

        Assert.Equal(2, await store.DeleteByCreatorAsync(Target));

        await using var connection = new SqliteConnection($"Data Source={Path.GetFullPath(_dbPath)}");
        await connection.OpenAsync();
        foreach (var table in new[] { "creator_deck_selection", "creator_manual_deck", "creator_skipped_deck", "creator_deck_metric" })
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT creator_slug FROM {table};";
            await using var rows = await command.ExecuteReaderAsync();
            Assert.True(await rows.ReadAsync());
            Assert.Equal("control-canon", rows.GetString(0));
            Assert.False(await rows.ReadAsync());
        }
    }

    [Fact]
    public async Task CreatorProfileSourceStore_DeleteByCreatorAsync_RemovesCanonicalAndHistoricalSlugsOnly()
    {
        var store = new CreatorProfileSourceStore(_dbPath);
        await store.UpsertAsync(CreateProfileSource("elk-canon"));
        await store.UpsertAsync(CreateProfileSource("3-3-elk-old"));
        await store.UpsertAsync(CreateProfileSource("control-canon"));

        var deleted = await store.DeleteByCreatorAsync(Target);

        Assert.Equal(2, deleted);
        Assert.Null(await store.GetBySlugAsync("elk-canon"));
        Assert.Null(await store.GetBySlugAsync("3-3-elk-old"));
        Assert.NotNull(await store.GetBySlugAsync("control-canon"));
    }

    /// <summary>Verifies that purging a builder also deletes its account rows.</summary>
    [Fact]
    public async Task CreatorProfileSourceStore_DeleteByCreatorAsync_AlsoRemovesAccounts()
    {
        var store = new CreatorProfileSourceStore(_dbPath);
        await store.UpsertAsync(CreateProfileSource("elk-canon"));
        await store.UpsertAsync(CreateProfileSource("3-3-elk-old"));
        await store.UpsertAsync(CreateProfileSource("control-canon"));
        await store.AddAccountAsync(new CreatorProfileAccount
        {
            Slug = "elk-canon",
            Platform = "moxfield",
            Username = "secondary",
            AddedUtc = DateTimeOffset.UtcNow
        });

        var deleted = await store.DeleteByCreatorAsync(Target);

        Assert.Equal(2, deleted);
        // Why: The account list hides orphaned rows, so verify the physical purge directly.
        await using var connection = new SqliteConnection($"Data Source={_dbPath}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT slug FROM creator_profile_account;";
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal("control-canon", reader.GetString(0));
        Assert.False(await reader.ReadAsync());
    }

    private static ContentSiteIndexRow CreateIndexRow(string source, string artifactPath, string youtubeVideoId)
        => new()
        {
            Id = 0,
            Source = source,
            Title = youtubeVideoId,
            VideoUrl = $"https://example.test/{youtubeVideoId}",
            ArtifactPath = artifactPath,
            IndexedUtc = DateTimeOffset.Parse("2026-09-23T00:00:00Z"),
            ArchetypeTags = [],
            BracketTags = [],
            CardCategoryTags = [],
            YoutubeVideoId = youtubeVideoId
        };

    private static StatedRuleCandidate CreateRule()
        => new()
        {
            Category = "curve",
            Metric = "avg_cmc",
            Comparator = "<=",
            SourceClip = "Keep the curve low.",
            Confidence = 0.9,
            VideoDateUtc = DateTimeOffset.Parse("2026-09-23T00:00:00Z")
        };

    private static CreatorDeckCacheEntry CreateDeckCacheEntry(string creatorSlug, string deckId)
        => new()
        {
            CreatorSlug = creatorSlug,
            DeckId = deckId,
            ContentHash = $"hash-{deckId}",
            Size = 100,
            ConfidenceMarker = "measured",
            Entries = [],
            CachedUtc = DateTimeOffset.Parse("2026-09-23T00:00:00Z")
        };

    private static CreatorProfileSource CreateProfileSource(string slug)
        => new()
        {
            Slug = slug,
            Platform = "archidekt",
            ProfileUsername = slug,
            ProfileUrl = $"https://archidekt.com/u/{slug}",
            UpdatedUtc = DateTimeOffset.Parse("2026-09-23T00:00:00Z")
        };
}
