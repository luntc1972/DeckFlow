using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Orchestration;

namespace DeckFlow.Studio.Tests;

/// <summary>Tests the site-index fake's export visibility contract.</summary>
public sealed class FakeContentSiteIndexStoreTests
{
    [Fact]
    public async Task MarkExportedAsync_TwoExports_HidesOmittedPreviouslyExportedRows()
    {
        var store = new FakeContentSiteIndexStore();
        store.Rows.AddRange([
            MakeRow("omitted"),
            MakeRow("retained"),
            MakeRow("new"),
            MakeRow("never-exported") with { IsVisible = true },
        ]);
        var first = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var second = first.AddDays(1);

        Assert.Equal(2, await store.MarkExportedAsync([
            (ContentSourceType.Youtube, "omitted"),
            (ContentSourceType.Youtube, "retained"),
        ], first));
        Assert.True(store.Rows[0].IsVisible);
        Assert.Equal(2, await store.MarkExportedAsync([
            (ContentSourceType.Youtube, "retained"),
            (ContentSourceType.Youtube, "new"),
        ], second));

        Assert.False(store.Rows[0].IsVisible);
        Assert.Equal(first, store.Rows[0].PushedToProdUtc);
        Assert.True(store.Rows[1].IsVisible);
        Assert.Equal(second, store.Rows[1].PushedToProdUtc);
        Assert.True(store.Rows[2].IsVisible);
        Assert.Equal(second, store.Rows[2].PushedToProdUtc);
        Assert.True(store.Rows[3].IsVisible);
        Assert.Null(store.Rows[3].PushedToProdUtc);
    }

    private static ContentSiteIndexRow MakeRow(string videoId)
        => new()
        {
            Id = 0,
            IndexedUtc = DateTimeOffset.UnixEpoch,
            ArchetypeTags = Array.Empty<string>(),
            BracketTags = Array.Empty<string>(),
            CardCategoryTags = Array.Empty<string>(),
            Source = "test-channel",
            Title = videoId,
            VideoUrl = $"https://youtu.be/{videoId}",
            ArtifactPath = $"content-kb/test-channel/{videoId}.md",
            YoutubeVideoId = videoId,
        };
}
