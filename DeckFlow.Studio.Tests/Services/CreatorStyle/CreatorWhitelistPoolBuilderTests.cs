using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge.CardGrounding;
using DeckFlow.Core.Models;
using DeckFlow.Core.Storage;
using DeckFlow.Studio.Services.CreatorStyle;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Studio.Tests.Services.CreatorStyle;

/// <summary>
/// Automated coverage for creator-whitelist pool assembly and DI composition.
/// </summary>
public sealed class CreatorWhitelistPoolBuilderTests
{
    private static void ClearPool(string path) => SqliteConnection.ClearPool(new SqliteConnection($"Data Source={Path.GetFullPath(path)}"));
    [Fact]
    public async Task BuildWithDiagnosticsAsync_SuppressedCreator_ReturnsEmptyWhileControlBuilds()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var suppressionStore = new FakeCreatorSuppressionStore();
        suppressionStore.Suppressed.Add("suppressed");
        var store = new FakeCreatorDeckCacheStore(
            Deck("suppressed", "deck-1", Mainboard("Arcane Signet")),
            Deck("control", "deck-2", Mainboard("Sol Ring")));
        var guard = new FakeCardGroundingGuard();
        var sut = new CreatorWhitelistPoolBuilder(store, guard, cache, suppressionStore, new FakeCreatorSuppressionGate(suppressionStore));

        CreatorWhitelistPoolBuildResult suppressed = await sut.BuildWithDiagnosticsAsync("suppressed", EmptyDeckContext());
        CreatorWhitelistPoolBuildResult control = await sut.BuildWithDiagnosticsAsync("control", EmptyDeckContext());

        Assert.Empty(suppressed.AcceptedNames);
        Assert.Equal(["Sol Ring"], control.AcceptedNames);
    }

    [Fact]
    public async Task BuildWithDiagnosticsAsync_LinkedSuppressedCreator_ReturnsEmptyWhileUnrelatedControlBuilds()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var suppressionStore = new FakeCreatorSuppressionStore();
        suppressionStore.Rows.Add(new CreatorSuppression { Slug = "linked-display", Aliases = [], Reason = "test", RequestedUtc = DateTimeOffset.UtcNow });
        var resolver = new FakeCreatorIdentityResolver();
        resolver.Identities["requested-slug"] = new CreatorIdentity("canonical", [], ["linked-display"], []);
        var store = new FakeCreatorDeckCacheStore(Deck("requested-slug", "deck-1", Mainboard("Arcane Signet")), Deck("control", "deck-2", Mainboard("Sol Ring")));
        var guard = new FakeCardGroundingGuard();
        var sut = new CreatorWhitelistPoolBuilder(store, guard, cache, suppressionStore, new CreatorSuppressionGate(resolver, suppressionStore));

        CreatorWhitelistPoolBuildResult suppressed = await sut.BuildWithDiagnosticsAsync("requested-slug", EmptyDeckContext());
        CreatorWhitelistPoolBuildResult control = await sut.BuildWithDiagnosticsAsync("control", EmptyDeckContext());

        Assert.Empty(suppressed.AcceptedNames);
        Assert.Equal(["Sol Ring"], control.AcceptedNames);
    }

    [Fact]
    public async Task BuildWithDiagnosticsAsync_SuppressionRevisionAndInvalidate_EvictCachedPool()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var suppressionStore = new FakeCreatorSuppressionStore();
        var store = new FakeCreatorDeckCacheStore(Deck("control", "deck-1", Mainboard("Sol Ring")));
        var guard = new FakeCardGroundingGuard();
        var sut = new CreatorWhitelistPoolBuilder(store, guard, cache, suppressionStore, new FakeCreatorSuppressionGate(suppressionStore));

        CreatorWhitelistPoolBuildResult cached = await sut.BuildWithDiagnosticsAsync("control", EmptyDeckContext());
        suppressionStore.Suppressed.Add("control");
        suppressionStore.Revision++;
        CreatorWhitelistPoolBuildResult suppressed = await sut.BuildWithDiagnosticsAsync("control", EmptyDeckContext());

        Assert.Equal(["Sol Ring"], cached.AcceptedNames);
        Assert.Empty(suppressed.AcceptedNames);
        Assert.Single(guard.ValidatedBatches);

        suppressionStore.Suppressed.Remove("control");
        suppressionStore.Revision++;
        await sut.BuildWithDiagnosticsAsync("control", EmptyDeckContext());
        sut.Invalidate("control");
        await sut.BuildWithDiagnosticsAsync("control", EmptyDeckContext());

        Assert.Equal(3, guard.ValidatedBatches.Count);
        Assert.Equal(3, store.GetByCreatorCallCount);
    }

    [Fact]
    public async Task BuildWithDiagnosticsAsync_SuppressionStoreThrows_ThrowsWithoutReturningPool()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var suppressionStore = new FakeCreatorSuppressionStore();
        var store = new FakeCreatorDeckCacheStore(Deck("control", "deck-1", Mainboard("Sol Ring")));
        var guard = new FakeCardGroundingGuard();
        var sut = new CreatorWhitelistPoolBuilder(store, guard, cache, suppressionStore, new FakeCreatorSuppressionGate(suppressionStore));

        CreatorWhitelistPoolBuildResult readable = await sut.BuildWithDiagnosticsAsync("control", EmptyDeckContext());
        suppressionStore.ReadException = new InvalidOperationException("suppression store unavailable");
        CreatorWhitelistPoolBuildResult? unavailable = null;
        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            unavailable = await sut.BuildWithDiagnosticsAsync("control", EmptyDeckContext()));

        Assert.Equal(["Sol Ring"], readable.AcceptedNames);
        Assert.Equal("suppression store unavailable", exception.Message);
        Assert.Null(unavailable);
    }

    [Fact]
    public async Task BuildAsync_FrequencyRanksByDistinctDeckCount()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var store = new FakeCreatorDeckCacheStore(
            Deck("ranker", "deck-1", Mainboard("Arcane Signet", "Lightning Greaves")),
            Deck("ranker", "deck-2", Mainboard("Arcane Signet", "Swords to Plowshares")),
            Deck("ranker", "deck-3", Mainboard("Arcane Signet", "Boros Signet")));
        var guard = new FakeCardGroundingGuard();
        var sut = new CreatorWhitelistPoolBuilder(store, guard, cache, new FakeCreatorSuppressionStore(), new FakeCreatorSuppressionGate(new FakeCreatorSuppressionStore()));

        IReadOnlyList<string> whitelist = (await sut.BuildWithDiagnosticsAsync("ranker", EmptyDeckContext())).AcceptedNames;

        Assert.Equal(
            ["Arcane Signet", "Boros Signet", "Lightning Greaves", "Swords to Plowshares"],
            whitelist);
        Assert.Equal(
            ["Arcane Signet", "Boros Signet", "Lightning Greaves", "Swords to Plowshares"],
            Assert.Single(guard.ValidatedBatches));
    }

    [Fact]
    public async Task BuildAsync_CapsRawPoolBeforeGuardValidation()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var entries = Enumerable.Range(1, 30)
            .Select(index => $"Card {index:00}")
            .ToArray();
        var store = new FakeCreatorDeckCacheStore(Deck("capped", "deck-1", Mainboard(entries)));
        var guard = new FakeCardGroundingGuard();
        var sut = new CreatorWhitelistPoolBuilder(store, guard, cache, new FakeCreatorSuppressionStore(), new FakeCreatorSuppressionGate(new FakeCreatorSuppressionStore()));

        IReadOnlyList<string> whitelist = (await sut.BuildWithDiagnosticsAsync("capped", EmptyDeckContext())).AcceptedNames;

        IReadOnlyList<string> validated = Assert.Single(guard.ValidatedBatches);
        Assert.Equal(25, validated.Count);
        Assert.Equal(validated, whitelist);
    }

    [Fact]
    public async Task BuildAsync_RejectedCandidatesAreDroppedAndAcceptedCanonicalNamesReturned()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var store = new FakeCreatorDeckCacheStore(
            Deck("guarded", "deck-1", Mainboard("Arcane Signet", "Hullbreacher", "Mystic Remora")));
        var guard = new FakeCardGroundingGuard(new Dictionary<string, CardGroundingVerdict>(StringComparer.Ordinal)
        {
            ["Arcane Signet"] = Accepted("Arcane Signet"),
            ["Hullbreacher"] = Rejected("Hullbreacher", CardGroundingRejectReason.NotLegal),
            ["Mystic Remora"] = Accepted("Mystic Remora Prime"),
        });
        var sut = new CreatorWhitelistPoolBuilder(store, guard, cache, new FakeCreatorSuppressionStore(), new FakeCreatorSuppressionGate(new FakeCreatorSuppressionStore()));

        IReadOnlyList<string> whitelist = (await sut.BuildWithDiagnosticsAsync("guarded", EmptyDeckContext())).AcceptedNames;

        Assert.Equal(["Arcane Signet", "Mystic Remora Prime"], whitelist);
        Assert.DoesNotContain("Hullbreacher", whitelist);
    }

    [Fact]
    public async Task BuildAsync_EmptyCorpusReturnsEmptyListWithoutCallingGuard()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var store = new FakeCreatorDeckCacheStore();
        var guard = new FakeCardGroundingGuard();
        var sut = new CreatorWhitelistPoolBuilder(store, guard, cache, new FakeCreatorSuppressionStore(), new FakeCreatorSuppressionGate(new FakeCreatorSuppressionStore()));

        IReadOnlyList<string> whitelist = (await sut.BuildWithDiagnosticsAsync("empty", EmptyDeckContext())).AcceptedNames;

        Assert.Empty(whitelist);
        Assert.Empty(guard.ValidatedBatches);
    }

    [Fact]
    public async Task BuildAsync_SecondCallForSameCreatorReusesCachedRawPoolButRevalidatesDeckContext()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var store = new FakeCreatorDeckCacheStore(
            Deck("cache-me", "deck-1", Mainboard("Arcane Signet", "Lightning Greaves")),
            Deck("cache-me", "deck-2", Mainboard("Arcane Signet", "Swiftfoot Boots")));
        var guard = new FakeCardGroundingGuard();
        var sut = new CreatorWhitelistPoolBuilder(store, guard, cache, new FakeCreatorSuppressionStore(), new FakeCreatorSuppressionGate(new FakeCreatorSuppressionStore()));

        IReadOnlyList<string> first = (await sut.BuildWithDiagnosticsAsync("cache-me", EmptyDeckContext(["arcane signet"]))).AcceptedNames;
        IReadOnlyList<string> second = (await sut.BuildWithDiagnosticsAsync(" cache-me ", EmptyDeckContext(["swiftfoot boots"]))).AcceptedNames;

        Assert.Equal(1, store.GetByCreatorCallCount);
        Assert.Equal(2, guard.ValidatedBatches.Count);
        Assert.Equal(2, guard.DeckContexts.Count);
        Assert.Contains("arcane signet", guard.DeckContexts[0].DeckCardNames);
        Assert.Contains("swiftfoot boots", guard.DeckContexts[1].DeckCardNames);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task BuildWithDiagnosticsAsync_UpstreamFailure_SurfacesDiagnosticFlag()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var store = new FakeCreatorDeckCacheStore(Deck("guarded", "deck-1", Mainboard("Arcane Signet", "Jeska's Will")));
        var guard = new FakeCardGroundingGuard(new Dictionary<string, CardGroundingVerdict>(StringComparer.Ordinal)
        {
            ["Arcane Signet"] = Accepted("Arcane Signet"),
            ["Jeska's Will"] = Rejected("Jeska's Will", CardGroundingRejectReason.UpstreamUnavailable),
        });
        var sut = new CreatorWhitelistPoolBuilder(store, guard, cache, new FakeCreatorSuppressionStore(), new FakeCreatorSuppressionGate(new FakeCreatorSuppressionStore()));

        CreatorWhitelistPoolBuildResult result = await sut.BuildWithDiagnosticsAsync("guarded", EmptyDeckContext());

        Assert.True(result.HasUpstreamFailure);
        Assert.Equal(["Arcane Signet"], result.AcceptedNames);
    }

    [Fact]
    public async Task BuildAsync_BlankNormalizedName_UsesCanonicalCardNormalizerFallback()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var store = new FakeCreatorDeckCacheStore(
            Deck("normalized", "deck-1",
                new DeckEntry
                {
                    Name = "Mystic Remora ★",
                    NormalizedName = string.Empty,
                    Quantity = 1,
                    Board = "mainboard",
                }),
            Deck("normalized", "deck-2", Mainboard("Mystic Remora")));
        var guard = new FakeCardGroundingGuard();
        var sut = new CreatorWhitelistPoolBuilder(store, guard, cache, new FakeCreatorSuppressionStore(), new FakeCreatorSuppressionGate(new FakeCreatorSuppressionStore()));

        IReadOnlyList<string> whitelist = (await sut.BuildWithDiagnosticsAsync("normalized", EmptyDeckContext())).AcceptedNames;

        Assert.Equal(["Mystic Remora"], whitelist);
        Assert.Equal(["Mystic Remora"], Assert.Single(guard.ValidatedBatches));
    }

    [Fact]
    public async Task BuildWithDiagnosticsAsync_CallerCancelsMidBuild_FactoryStillPopulatesCache()
    {
        // Why (WR-15): IMemoryCache.GetOrCreateAsync gives no stampede protection, so the
        // caller that happens to run the raw-pool factory must not fault (or leave the cache
        // unpopulated) just because that particular caller's own request was cancelled - other
        // callers for the same creator are relying on the populated entry.
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var store = new GatedCreatorDeckCacheStore(Deck("stampede", "deck-1", Mainboard("Sol Ring")));
        var guard = new FakeCardGroundingGuard();
        var sut = new CreatorWhitelistPoolBuilder(store, guard, cache, new FakeCreatorSuppressionStore(), new FakeCreatorSuppressionGate(new FakeCreatorSuppressionStore()));
        using var cts = new CancellationTokenSource();

        Task<CreatorWhitelistPoolBuildResult> firstCall = sut.BuildWithDiagnosticsAsync("stampede", EmptyDeckContext(), cts.Token);
        await store.EnteredGetByCreator.Task;
        cts.Cancel();
        store.Release();

        CreatorWhitelistPoolBuildResult result = await firstCall;

        Assert.Equal(["Sol Ring"], result.AcceptedNames);
        Assert.False(
            store.ReceivedToken.IsCancellationRequested,
            "The raw-pool factory must run under CancellationToken.None, not the calling request's token.");

        IReadOnlyList<string> second = (await sut.BuildWithDiagnosticsAsync("stampede", EmptyDeckContext())).AcceptedNames;

        Assert.Equal(["Sol Ring"], second);
        Assert.Equal(1, store.GetByCreatorCallCount);
    }

    [Fact]
    public async Task ServiceCollection_ValidateOnBuild_ResolvesCreatorWhitelistPoolBuilder()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), "deckflow-98-03-di", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);
        var databasePath = Path.Combine(tempDirectory, "creator-deck-cache.db");

        try
        {
            var services = new ServiceCollection();
            services.AddMemoryCache();
            services.AddSingleton<ICreatorDeckCacheStore>(_ =>
                new CreatorDeckCacheStore(RelationalDatabaseConnection.FromSqlitePath(databasePath)));
            services.AddSingleton<ICardGroundingGuard, FakeCardGroundingGuard>();
            var suppressionStore = new FakeCreatorSuppressionStore();
            suppressionStore.Suppressed.Add("suppressed");
            services.AddSingleton<ICreatorSuppressionStore>(suppressionStore);
            services.AddSingleton<ICreatorSuppressionGate>(new FakeCreatorSuppressionGate(suppressionStore));
            services.AddSingleton<CreatorWhitelistPoolBuilder>();

            using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateOnBuild = true,
                ValidateScopes = true,
            });

            CreatorWhitelistPoolBuilder builder = provider.GetRequiredService<CreatorWhitelistPoolBuilder>();
            CreatorWhitelistPoolBuildResult result = await builder.BuildWithDiagnosticsAsync("suppressed", EmptyDeckContext());

            Assert.Empty(result.AcceptedNames);
        }
        finally
        {
            ClearPool(databasePath);
            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory, recursive: true);
            }
        }
    }

    private static CreatorDeckCacheEntry Deck(string creatorSlug, string deckId, params DeckEntry[] entries)
        => new()
        {
            CreatorSlug = creatorSlug,
            DeckId = deckId,
            ContentHash = $"{deckId}-hash",
            Size = entries.Sum(entry => entry.Quantity),
            ConfidenceMarker = "fixture",
            Entries = entries,
            CachedUtc = new DateTimeOffset(2026, 7, 19, 0, 0, 0, TimeSpan.Zero),
        };

    private static DeckEntry[] Mainboard(params string[] cardNames)
        => [.. cardNames
            .Select(cardName => new DeckEntry
            {
                Name = cardName,
                NormalizedName = cardName.Trim().ToLowerInvariant(),
                Quantity = 1,
                Board = "mainboard",
            })];

    private static CardGroundingDeckContext EmptyDeckContext(params string[] deckCardNames)
        => new()
        {
            CommanderColorIdentity = new HashSet<string>(StringComparer.Ordinal) { "W", "U", "B", "R", "G" },
            DeckProducedColors = new HashSet<char> { 'W', 'U', 'B', 'R', 'G' },
            DeckCardNames = new HashSet<string>(deckCardNames, StringComparer.Ordinal),
        };

    private static CardGroundingVerdict Accepted(string canonicalName)
        => new()
        {
            Accepted = true,
            CanonicalName = canonicalName,
            RejectReason = CardGroundingRejectReason.None,
        };

    private static CardGroundingVerdict Rejected(string canonicalName, CardGroundingRejectReason reason)
        => new()
        {
            Accepted = false,
            CanonicalName = canonicalName,
            RejectReason = reason,
        };

    /// <summary>
    /// A <see cref="ICreatorDeckCacheStore"/> double whose <see cref="GetByCreatorAsync"/> blocks
    /// until <see cref="Release"/> is called, recording the token it was invoked with, so a test
    /// can cancel the calling request's token mid-flight and assert the factory does not observe it.
    /// </summary>
    private sealed class GatedCreatorDeckCacheStore(params CreatorDeckCacheEntry[] entries) : ICreatorDeckCacheStore
    {
        public Task<int> DeleteByCreatorAsync(CreatorIdentity identity, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> DeleteExceptAsync(string creatorSlug, IReadOnlyCollection<string> keepDeckIds, CancellationToken cancellationToken = default) => Task.FromResult(0);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource EnteredGetByCreator { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int GetByCreatorCallCount { get; private set; }

        public CancellationToken ReceivedToken { get; private set; }

        public void Release() => _release.TrySetResult();

        public Task EnsureSchemaAsync(CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<string?> GetContentHashAsync(string creatorSlug, string deckId, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(null);

        public async Task<IReadOnlyList<CreatorDeckCacheEntry>> GetByCreatorAsync(string creatorSlug, CancellationToken cancellationToken = default)
        {
            GetByCreatorCallCount++;
            ReceivedToken = cancellationToken;
            EnteredGetByCreator.TrySetResult();
            await _release.Task.ConfigureAwait(false);

            return [.. entries.Where(entry => string.Equals(entry.CreatorSlug, creatorSlug, StringComparison.Ordinal))];
        }

        public Task UpsertAsync(CreatorDeckCacheEntry entry, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("Test store does not support writes.");
    }

    private sealed class FakeCreatorDeckCacheStore(params CreatorDeckCacheEntry[] entries) : ICreatorDeckCacheStore
    {
        public Task<int> DeleteByCreatorAsync(CreatorIdentity identity, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> DeleteExceptAsync(string creatorSlug, IReadOnlyCollection<string> keepDeckIds, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public int GetByCreatorCallCount { get; private set; }

        public Task EnsureSchemaAsync(CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<string?> GetContentHashAsync(string creatorSlug, string deckId, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(null);

        public Task<IReadOnlyList<CreatorDeckCacheEntry>> GetByCreatorAsync(string creatorSlug, CancellationToken cancellationToken = default)
        {
            GetByCreatorCallCount++;
            IReadOnlyList<CreatorDeckCacheEntry> matches = [.. entries.Where(entry => string.Equals(entry.CreatorSlug, creatorSlug, StringComparison.Ordinal))];
            return Task.FromResult(matches);
        }

        public Task UpsertAsync(CreatorDeckCacheEntry entry, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("Test store does not support writes.");
    }

    private sealed class FakeCardGroundingGuard : ICardGroundingGuard
    {
        private readonly IReadOnlyDictionary<string, CardGroundingVerdict> _verdicts;

        public FakeCardGroundingGuard()
            : this(new Dictionary<string, CardGroundingVerdict>(StringComparer.Ordinal))
        {
        }

        public FakeCardGroundingGuard(IReadOnlyDictionary<string, CardGroundingVerdict> verdicts)
        {
            _verdicts = verdicts;
        }

        public List<IReadOnlyList<string>> ValidatedBatches { get; } = [];

        public List<CardGroundingDeckContext> DeckContexts { get; } = [];

        public Task<CardGroundingVerdict> TryValidateAsync(
            string candidateName,
            CardGroundingDeckContext deckContext,
            CancellationToken cancellationToken = default)
            => Task.FromResult(_verdicts.TryGetValue(candidateName, out var verdict) ? verdict : Accepted(candidateName));

        public Task<CardGroundingBatchResult> ValidateAllAsync(
            IReadOnlyList<string> candidateNames,
            CardGroundingDeckContext deckContext,
            CancellationToken cancellationToken = default)
        {
            ValidatedBatches.Add([.. candidateNames]);
            DeckContexts.Add(deckContext);

            IReadOnlyList<CardGroundingVerdict> verdicts = [.. candidateNames.Select(candidateName => _verdicts.TryGetValue(candidateName, out var verdict) ? verdict : Accepted(candidateName))];

            return Task.FromResult(new CardGroundingBatchResult
            {
                Verdicts = verdicts,
                HasUpstreamFailure = verdicts.Any(verdict => verdict.RejectReason == CardGroundingRejectReason.UpstreamUnavailable),
            });
        }
    }
}
