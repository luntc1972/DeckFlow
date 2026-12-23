using Dapper;
using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Storage;
using Npgsql;

namespace DeckFlow.Core.Tests.Content;

public sealed class ContentVideoStorePostgresTests
{
    [CreatorSuppressionPostgresFact]
    public async Task PublishRedistillAsync_NewOutput_ReplacesPreviousRows()
    {
        await WithIsolatedSchemaAsync(async database =>
        {
            var store = new ContentVideoStore(database);
            var sourceId = await InsertSourceAsync(database);
            const string key = "replace-video";
            var videoId = await InsertVideoAsync(store, sourceId, key);
            await store.InsertSummaryAsync(videoId, "Old summary");
            await store.InsertClipAsync(videoId, 12, "Old clip", 0);
            await store.InsertTagAsync(videoId, ContentTagDimension.Bracket, "Optimized");

            (int TimestampS, string Excerpt, int SortOrder)[] clips = [(24, "First clip", 0), (8, "Second clip", 1)];
            var tags = new Dictionary<string, IReadOnlyList<string>>
            {
                [ContentTagDimension.Bracket] = ["High-Power"],
                [ContentTagDimension.Archetype] = ["Control"],
            };

            var index = new ContentSiteIndexStore(database);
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
            var publisher = new ContentRevisionPublisher(store, index);
            await publisher.PublishRedistillAsync(videoId, indexRow, "New summary", clips, tags,
                static commit => commit(), static (_, _) => { });

            await using var connection = new NpgsqlConnection(database.ConnectionString);
            await connection.OpenAsync();
            var parameters = new { videoId };
            var summary = await connection.QuerySingleAsync<string>(
                "SELECT body FROM content_summaries WHERE video_id = @videoId", parameters);
            var storedClips = await connection.QueryAsync<(int TimestampS, string Excerpt, int SortOrder)>(
                "SELECT timestamp_s, excerpt, sort_order FROM content_clips WHERE video_id = @videoId ORDER BY sort_order", parameters);
            var storedTags = await connection.QueryAsync<(string Dimension, string TagValue)>(
                "SELECT dimension, tag_value FROM content_tags WHERE video_id = @videoId ORDER BY dimension, tag_value", parameters);

            Assert.Equal("New summary", summary);
            Assert.Equal(clips, storedClips);
            Assert.Equal(
                [(ContentTagDimension.Archetype, "Control"), (ContentTagDimension.Bracket, "High-Power")],
                storedTags);
        });
    }

    [CreatorSuppressionPostgresFact]
    public async Task ListLegacyBracketTaggedItemsAsync_ReturnsOnlyLegacyItemsWithStoredCasing()
    {
        await WithIsolatedSchemaAsync(async database =>
        {
            var store = new ContentVideoStore(database);
            var sourceId = await InsertSourceAsync(database);
            var legacyId = await InsertVideoAsync(store, sourceId, "legacy-video");
            var currentId = await InsertVideoAsync(store, sourceId, "current-video");
            await store.InsertTagAsync(legacyId, ContentTagDimension.Bracket, "oPtImIzEd");
            await store.InsertTagAsync(legacyId, ContentTagDimension.Archetype, "Aggro");
            await store.InsertTagAsync(currentId, ContentTagDimension.Bracket, "Unlimited");
            await store.InsertTagAsync(currentId, ContentTagDimension.Bracket, "cEDH");

            var item = Assert.Single(await store.ListLegacyBracketTaggedItemsAsync());

            Assert.Equal(ContentSourceType.Youtube, item.KeyType);
            Assert.Equal("legacy-video", item.Key);
            Assert.Equal("oPtImIzEd", Assert.Single(item.BracketTags));
        });
    }

    private static Task<long> InsertSourceAsync(RelationalDatabaseConnection database)
        => new ContentSourceStore(database).InsertSourceAsync(
            "test-channel", "Test channel", ContentSourceType.Youtube, "https://example.test/channel");

    private static Task<long> InsertVideoAsync(ContentVideoStore store, long sourceId, string key)
        => store.InsertVideoAsync(
            sourceId, key, null, "Test item", $"https://example.test/{key}", null, TranscriptStatus.Pending);

    private static async Task WithIsolatedSchemaAsync(Func<RelationalDatabaseConnection, Task> test)
    {
        var schema = $"content_video_test_{Guid.NewGuid():N}";
        var connectionString = Environment.GetEnvironmentVariable("DECKFLOW_TEST_POSTGRES")!;
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await admin.ExecuteAsync($"CREATE SCHEMA {schema};");

        try
        {
            var scopedConnection = new NpgsqlConnectionStringBuilder(connectionString)
            {
                SearchPath = schema,
                Pooling = false,
            };
            await test(new RelationalDatabaseConnection(RelationalDatabaseProvider.Postgres, scopedConnection.ConnectionString));
        }
        finally
        {
            await admin.ExecuteAsync($"DROP SCHEMA {schema} CASCADE;");
        }
    }
}
