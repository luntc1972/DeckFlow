using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge;
using DeckFlow.Core.Knowledge.MeasuredStyleExtraction;
using DeckFlow.Core.Models;
using DeckFlow.Web.Services;
using DeckFlow.Studio.Services.CreatorStyle;
using Microsoft.Data.Sqlite;
using Polly.CircuitBreaker;
using Xunit;

namespace DeckFlow.Studio.Tests.Services.CreatorStyle;

public sealed class CreatorDeckCategoryResolverTests
{
    private static void ClearPool(string path) => SqliteConnection.ClearPool(new SqliteConnection($"Data Source={Path.GetFullPath(path)}"));
    [Fact]
    public async Task ResolveAsync_BrokenCircuitForOneCard_SkipsCardAndContinues()
    {
        var directory = Path.Combine(Path.GetTempPath(), "deckflow-category-resolver-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            var repository = new CategoryKnowledgeRepository(Path.Combine(directory, "knowledge.db"));
            var resolver = new CreatorDeckCategoryResolver(
                repository,
                new ThrowingTaggerLookupService("Broken Card"));

            var result = await resolver.ResolveAsync([
                new CreatorDeckSample
                {
                    DeckId = "deck-1",
                    Entries =
                    [
                        CreateEntry("Broken Card"),
                        CreateEntry("Healthy Card")
                    ],
                    CardCount = 2,
                    ConfidenceMarker = "test"
                }]);

            Assert.DoesNotContain("Broken Card", result.Keys);
            Assert.Equal(["ramp"], result["Healthy Card"]);
        }
        finally
        {
            ClearPool(Path.Combine(directory, "knowledge.db"));
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Verifies that fresh cached tags bypass Tagger and use a 30-day cutoff.</summary>
    [Fact]
    public async Task ResolveAsync_FreshCacheHit_SkipsTagger()
    {
        using var fixture = new ResolverFixture();
        var cache = new FakeCardTagCache();
        await cache.SaveAsync("cached card", ["draw"], DateTimeOffset.UtcNow);
        var tagger = new FakeTaggerLookupService(_ => ["ramp"]);
        var resolver = new CreatorDeckCategoryResolver(fixture.Repository, tagger, cardTagCache: cache);

        var beforeLookup = DateTimeOffset.UtcNow;
        var result = await resolver.ResolveAsync(CreateSamples("Cached Card"));

        var read = Assert.Single(cache.Reads);
        Assert.Equal(["Cached Card"], read.Names);
        Assert.InRange(read.FreshSinceUtc, beforeLookup.AddDays(-30), DateTimeOffset.UtcNow.AddDays(-30));
        Assert.Empty(tagger.Requests);
        Assert.Equal(["draw"], result["Cached Card"]);
    }

    /// <summary>Verifies that a distinct cache miss calls Tagger once and saves its response.</summary>
    [Fact]
    public async Task ResolveAsync_CacheMiss_FetchesAndSavesTagsOnce()
    {
        using var fixture = new ResolverFixture();
        var cache = new FakeCardTagCache();
        var tagger = new FakeTaggerLookupService(_ => ["ramp"]);
        var resolver = new CreatorDeckCategoryResolver(fixture.Repository, tagger, cardTagCache: cache);

        var result = await resolver.ResolveAsync(CreateSamples("New Card", "new card"));

        Assert.Equal(["New Card"], Assert.Single(cache.Reads).Names);
        Assert.Equal(["New Card"], tagger.Requests);
        Assert.Equal(["New Card"], cache.Saves);
        Assert.Equal(["ramp"], result["New Card"]);
    }

    /// <summary>Verifies that an empty Tagger response is eligible for a later retry.</summary>
    [Fact]
    public async Task ResolveAsync_EmptyTaggerResponse_DoesNotSave()
    {
        using var fixture = new ResolverFixture();
        var cache = new FakeCardTagCache();
        var tagger = new FakeTaggerLookupService(_ => []);
        var resolver = new CreatorDeckCategoryResolver(fixture.Repository, tagger, cardTagCache: cache);
        var samples = CreateSamples("Untagged Card");

        var result = await resolver.ResolveAsync(samples);
        await resolver.ResolveAsync(samples);

        Assert.Empty(result["Untagged Card"]);
        Assert.Empty(cache.Saves);
        Assert.Equal(["Untagged Card", "Untagged Card"], tagger.Requests);
    }

    /// <summary>Verifies that cancellation preserves completed lookups for the next resolver instance.</summary>
    [Fact]
    public async Task ResolveAsync_AfterCancellation_FetchesOnlyRemainingCards()
    {
        using var fixture = new ResolverFixture();
        using var cancellation = new CancellationTokenSource();
        var firstTagger = new FakeTaggerLookupService(cardName =>
        {
            if (cardName == "Second Card")
            {
                cancellation.Cancel();
            }

            return ["ramp"];
        });
        var firstResolver = new CreatorDeckCategoryResolver(
            fixture.Repository, firstTagger, cardTagCache: new CreatorDeckCacheStore(fixture.CachePath));
        var samples = CreateSamples("First Card", "Second Card", "Third Card");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => firstResolver.ResolveAsync(samples, cancellation.Token));
        Assert.Equal(["First Card", "Second Card"], firstTagger.Requests);

        var secondTagger = new FakeTaggerLookupService(_ => ["draw"]);
        var secondResolver = new CreatorDeckCategoryResolver(
            fixture.Repository, secondTagger, cardTagCache: new CreatorDeckCacheStore(fixture.CachePath));
        var result = await secondResolver.ResolveAsync(samples);

        Assert.Equal(["Third Card"], secondTagger.Requests);
        Assert.Equal(["ramp"], result["First Card"]);
        Assert.Equal(["ramp"], result["Second Card"]);
        Assert.Equal(["draw"], result["Third Card"]);
    }

    /// <summary>Verifies that unsuccessful cache reads and writes still return Tagger categories.</summary>
    [Fact]
    public async Task ResolveAsync_CacheReadAndWriteFail_ReturnsTaggerResults()
    {
        using var fixture = new ResolverFixture();
        var tagger = new FakeTaggerLookupService(_ => ["ramp"]);
        var resolver = new CreatorDeckCategoryResolver(
            fixture.Repository, tagger, cardTagCache: new ThrowingCardTagCache());

        var result = await resolver.ResolveAsync(CreateSamples("First Card", "Second Card"));

        Assert.Equal(["First Card", "Second Card"], tagger.Requests);
        Assert.Equal(["ramp"], result["First Card"]);
        Assert.Equal(["ramp"], result["Second Card"]);
    }

    /// <summary>Verifies that only names without harvested categories reach the cache and Tagger.</summary>
    [Fact]
    public async Task ResolveAsync_RepositoryHit_ExcludesNameFromCacheAndTagger()
    {
        using var fixture = new ResolverFixture();
        await fixture.Repository.PersistObservedCategoriesAsync("fixture-categories", "Known Card", ["draw"]);
        var cache = new FakeCardTagCache();
        var tagger = new FakeTaggerLookupService(_ => ["ramp"]);
        var resolver = new CreatorDeckCategoryResolver(fixture.Repository, tagger, cardTagCache: cache);

        var result = await resolver.ResolveAsync(CreateSamples("Known Card", "New Card"));

        Assert.Equal(["New Card"], Assert.Single(cache.Reads).Names);
        Assert.Equal(["New Card"], tagger.Requests);
        Assert.Equal(["New Card"], cache.Saves);
        Assert.Equal(["draw"], result["Known Card"]);
        Assert.Equal(["ramp"], result["New Card"]);
    }

    private static CreatorDeckSample[] CreateSamples(params string[] cardNames)
        =>
        [
            new CreatorDeckSample
            {
                DeckId = "deck-1",
                Entries = cardNames.Select(CreateEntry).ToArray(),
                CardCount = cardNames.Length,
                ConfidenceMarker = "test"
            }
        ];

    private sealed class ResolverFixture : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "deckflow-category-resolver-tests", Guid.NewGuid().ToString("N"));
        private string KnowledgePath => Path.Combine(_directory, "knowledge.db");

        internal CategoryKnowledgeRepository Repository { get; }
        internal string CachePath => Path.Combine(_directory, "deck-cache.db");

        internal ResolverFixture()
        {
            Directory.CreateDirectory(_directory);
            Repository = new CategoryKnowledgeRepository(KnowledgePath);
        }

        /// <inheritdoc />
        public void Dispose()
        {
            ClearPool(KnowledgePath);
            ClearPool(CachePath);
            Directory.Delete(_directory, recursive: true);
        }
    }

    private sealed class FakeCardTagCache : ICreatorCardTagCache
    {
        private readonly Dictionary<string, (IReadOnlyList<string> Tags, DateTimeOffset FetchedUtc)> _entries =
            new(StringComparer.OrdinalIgnoreCase);

        internal List<(string[] Names, DateTimeOffset FreshSinceUtc)> Reads { get; } = [];
        internal List<string> Saves { get; } = [];

        /// <inheritdoc />
        public Task<int> CountFetchedSinceAsync(DateTimeOffset sinceUtc, CancellationToken cancellationToken = default)
            => Task.FromResult(_entries.Values.Count(entry => entry.FetchedUtc >= sinceUtc));

        /// <inheritdoc />
        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetAsync(
            IReadOnlyCollection<string> cardNames, DateTimeOffset freshSinceUtc, CancellationToken cancellationToken = default)
        {
            Reads.Add((cardNames.ToArray(), freshSinceUtc));
            IReadOnlyDictionary<string, IReadOnlyList<string>> result = cardNames
                .Where(name => _entries.TryGetValue(name, out var entry) && entry.FetchedUtc >= freshSinceUtc)
                .ToDictionary(name => name, name => _entries[name].Tags, StringComparer.OrdinalIgnoreCase);
            return Task.FromResult(result);
        }

        /// <inheritdoc />
        public Task SaveAsync(
            string cardName, IReadOnlyList<string> tags, DateTimeOffset fetchedUtc, CancellationToken cancellationToken = default)
        {
            Saves.Add(cardName);
            _entries[cardName] = (tags, fetchedUtc);
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingCardTagCache : ICreatorCardTagCache
    {
        /// <inheritdoc />
        public Task<int> CountFetchedSinceAsync(DateTimeOffset sinceUtc, CancellationToken cancellationToken = default)
            => throw new IOException("Test cache read failed.");

        /// <inheritdoc />
        public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetAsync(
            IReadOnlyCollection<string> cardNames, DateTimeOffset freshSinceUtc, CancellationToken cancellationToken = default)
            => throw new IOException("Test cache read failed.");

        /// <inheritdoc />
        public Task SaveAsync(
            string cardName, IReadOnlyList<string> tags, DateTimeOffset fetchedUtc, CancellationToken cancellationToken = default)
            => throw new IOException("Test cache write failed.");
    }

    private sealed class FakeTaggerLookupService(Func<string, IReadOnlyList<string>> lookup) : IScryfallTaggerLookupService
    {
        internal List<string> Requests { get; } = [];

        /// <inheritdoc />
        public Task<IReadOnlyList<string>> LookupOracleTagsAsync(
            string cardName, CancellationToken cancellationToken = default)
        {
            Requests.Add(cardName);
            return Task.FromResult(lookup(cardName));
        }
    }

    private static DeckEntry CreateEntry(string name)
        => new()
        {
            Name = name,
            NormalizedName = name.ToLowerInvariant(),
            Quantity = 1,
            Board = "mainboard"
        };

    private sealed class ThrowingTaggerLookupService(string brokenCard) : IScryfallTaggerLookupService
    {
        public Task<IReadOnlyList<string>> LookupOracleTagsAsync(
            string cardName,
            CancellationToken cancellationToken = default)
            => cardName == brokenCard
                ? throw new BrokenCircuitException("test circuit is open")
                : Task.FromResult<IReadOnlyList<string>>(["ramp"]);
    }
}
