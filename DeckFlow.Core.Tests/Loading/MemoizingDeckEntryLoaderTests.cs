using DeckFlow.Core.Loading;
using DeckFlow.Core.Models;
using DeckFlow.Core.Parsing;
using Xunit;

namespace DeckFlow.Core.Tests.Loading;

public sealed class MemoizingDeckEntryLoaderTests
{
    [Fact]
    public async Task LoadFromSourceAsync_SameSourceTwice_CallsInnerOnce()
    {
        var inner = new CountingLoader();
        var loader = new MemoizingDeckEntryLoader(inner);
        await loader.LoadFromSourceAsync("deck");
        await loader.LoadFromSourceAsync("deck");
        Assert.Equal(1, inner.SourceCalls);
    }

    [Fact]
    public async Task LoadFromSourceAsync_DifferentSourceOrBehavior_CallsInnerPerKey()
    {
        var inner = new CountingLoader();
        var loader = new MemoizingDeckEntryLoader(inner);
        await loader.LoadFromSourceAsync("deck");
        await loader.LoadFromSourceAsync("Deck");
        await loader.LoadFromSourceAsync("deck", UnrecognizedPasteBehavior.PropagateParseException);
        await loader.LoadFromSourceAsync("deck");
        Assert.Equal(3, inner.SourceCalls);
    }

    [Fact]
    public async Task LoadFromSourceAsync_InnerThrows_DoesNotCacheAndRethrowsSameException()
    {
        var exception = new DeckParseException("invalid deck");
        var inner = new CountingLoader { Failure = exception };
        var loader = new MemoizingDeckEntryLoader(inner);
        Assert.Same(exception, await Assert.ThrowsAsync<DeckParseException>(() => loader.LoadFromSourceAsync("deck")));
        inner.Failure = null;
        await loader.LoadFromSourceAsync("deck");
        Assert.Equal(2, inner.SourceCalls);
    }

    [Fact]
    public async Task LoadFromSourceAsync_CachedResult_ReturnsIndependentListWithSameMetadata()
    {
        var inner = new CountingLoader();
        var loader = new MemoizingDeckEntryLoader(inner);
        var first = await loader.LoadFromSourceAsync("deck");
        first.Entries.Clear();
        var second = await loader.LoadFromSourceAsync("deck");
        Assert.NotSame(first.Entries, second.Entries);
        Assert.NotSame(inner.Result.Entries, second.Entries);
        Assert.Equal(Assert.Single(inner.Result.Entries), Assert.Single(second.Entries));
        Assert.Equal("notice", second.FallbackNotice);
        Assert.Equal("companion", second.DetectedCompanionName);
        Assert.True(second.IncludedBoardsUnavailable);
        Assert.Equal("deck name", second.DeckName);
        Assert.Equal(1, inner.SourceCalls);
    }

    [Fact]
    public async Task LoadAsyncAndValidateCommanderDeckSize_PassThroughUncached()
    {
        var inner = new CountingLoader();
        var loader = new MemoizingDeckEntryLoader(inner);
        var request = new DeckLoadRequest(default, default, "deck");
        Assert.Same(inner.Result.Entries, await loader.LoadAsync(request));
        await loader.LoadAsync(request);
        loader.ValidateCommanderDeckSize("Commander", inner.Result.Entries);
        loader.ValidateCommanderDeckSize("Commander", inner.Result.Entries);
        Assert.Equal(2, inner.LoadCalls);
        Assert.Equal(2, inner.ValidationCalls);
    }

    [Fact]
    public void Constructor_NullInner_Throws() => Assert.Throws<ArgumentNullException>(() => new MemoizingDeckEntryLoader(null!));

    private sealed class CountingLoader : IDeckEntryLoader
    {
        public int SourceCalls { get; private set; }
        public int LoadCalls { get; private set; }
        public int ValidationCalls { get; private set; }
        public Exception? Failure { get; set; }
        public DeckSourceLoadResult Result { get; } = new([new DeckEntry { Name = "Island", NormalizedName = "island", Quantity = 1, Board = "main" }], "notice", "companion", true) { DeckName = "deck name" };

        public Task<DeckSourceLoadResult> LoadFromSourceAsync(string deckSource, UnrecognizedPasteBehavior unrecognizedBehavior = UnrecognizedPasteBehavior.ThrowNotRecognized, CancellationToken cancellationToken = default)
        {
            SourceCalls++;
            return Failure is { } failure ? Task.FromException<DeckSourceLoadResult>(failure) : Task.FromResult(Result);
        }

        public Task<List<DeckEntry>> LoadAsync(DeckLoadRequest request, CancellationToken cancellationToken = default)
        {
            LoadCalls++;
            return Task.FromResult(Result.Entries);
        }

        public void ValidateCommanderDeckSize(string systemName, IReadOnlyList<DeckEntry> entries, int requiredDeckSize = 100) => ValidationCalls++;
    }
}
