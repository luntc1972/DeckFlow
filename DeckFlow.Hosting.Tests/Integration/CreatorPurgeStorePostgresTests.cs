using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Storage;
using Xunit;

namespace DeckFlow.Web.Tests.Integration;

/// <summary>PostgreSQL integration coverage for creator-purge store deletes.</summary>
public sealed class CreatorPurgeStorePostgresTests : IClassFixture<PostgresContainerFixture>
{
    private readonly PostgresContainerFixture _fixture;

    public CreatorPurgeStorePostgresTests(PostgresContainerFixture fixture)
    {
        _fixture = fixture;
    }

    [PostgresFact]
    public async Task ContentVideoStore_DeleteByCreatorAsync_RemovesTargetVideosAndClipsOnly()
    {
        var connectionString = await _fixture.GetConnectionStringOrSkipAsync();
        var connection = new RelationalDatabaseConnection(RelationalDatabaseProvider.Postgres, connectionString);
        var sourceStore = new ContentSourceStore(connection);
        var videoStore = new ContentVideoStore(connection);
        var suffix = Guid.NewGuid().ToString("N");
        var targetSlug = $"purge-target-{suffix}";
        var controlSlug = $"purge-control-{suffix}";
        var targetSourceId = await sourceStore.InsertSourceAsync(targetSlug, "Purge Target", "youtube_channel", $"https://example.test/{targetSlug}");
        var controlSourceId = await sourceStore.InsertSourceAsync(controlSlug, "Purge Control", "youtube_channel", $"https://example.test/{controlSlug}");
        var targetVideoId = await videoStore.InsertVideoAsync(targetSourceId, $"target-{suffix}", null, "Target", "https://example.test/target", null, TranscriptStatus.Pending);
        var controlVideoId = await videoStore.InsertVideoAsync(controlSourceId, $"control-{suffix}", null, "Control", "https://example.test/control", null, TranscriptStatus.Pending);
        await videoStore.InsertClipAsync(targetVideoId, 1, "target clip", 1);
        await videoStore.InsertClipAsync(controlVideoId, 1, "control clip", 1);

        var deleted = await videoStore.DeleteByCreatorAsync(new CreatorIdentity(targetSlug, [targetSourceId], ["Purge Target"], []));

        Assert.Equal(2, deleted);
        Assert.Equal(0, await videoStore.CountClipsByVideoAsync(targetVideoId));
        Assert.Equal(1, await videoStore.CountClipsByVideoAsync(controlVideoId));
    }
}
