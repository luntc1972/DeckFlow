using System.Reflection;
using DeckFlow.Core.CutLab;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.CutLab;
using DeckFlow.Web.Tests.TestDoubles;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Coverage for the Cut Lab resolved-card cache.</summary>
public sealed class CutLabResolvedCardCacheTests
{
    /// <summary>Implicit updates retain misses for the same deterministic pool.</summary>
    [Fact]
    public void Set_NullMissingNames_PreservesKnownMissingNames()
    {
        var cache = new CutLabResolvedCardCache();
        IReadOnlyList<ScryfallCardData> cards = [new() { Name = "Arcane Signet" }];
        string key = CutLabResolvedCardCache.ComputePoolKey([("Arcane Signet", 1), ("Missing Card", 1)]);
        cache.Set(key, cards, ["Missing Card"]);

        cache.Set(key, cards);

        Assert.True(cache.TryGetKnownMissingNames(key, out var missingNames));
        Assert.NotNull(missingNames);
        Assert.Contains(CutLabCardNames.Normalize("Missing Card"), missingNames);
    }

    /// <summary>Implicit updates remove normalized names that have since resolved.</summary>
    [Fact]
    public void Set_PreviouslyMissingCardNowResolved_RemovesOnlyResolvedMiss()
    {
        var cache = new CutLabResolvedCardCache();
        IReadOnlyList<ScryfallCardData> cards = [new() { Name = "Arcane Signet" }];
        string key = CutLabResolvedCardCache.ComputePoolKey([("Arcane Signet", 1), ("X", 1), ("Still Missing", 1)]);
        cache.Set(key, cards, ["X", "Still Missing"]);

        cache.Set(key, [.. cards, new ScryfallCardData { Name = " x " }]);

        Assert.True(cache.TryGetKnownMissingNames(key, out var missingNames));
        Assert.NotNull(missingNames);
        Assert.DoesNotContain(CutLabCardNames.Normalize("X"), missingNames);
        Assert.Contains(CutLabCardNames.Normalize("Still Missing"), missingNames);
    }

    /// <summary>An explicit empty collection replaces all previously cached misses.</summary>
    [Fact]
    public void Set_ExplicitEmptyMissingNames_ClearsKnownMissingNames()
    {
        var cache = new CutLabResolvedCardCache();
        IReadOnlyList<ScryfallCardData> cards = [new() { Name = "Arcane Signet" }];
        string key = CutLabResolvedCardCache.ComputePoolKey([("Arcane Signet", 1), ("X", 1)]);
        cache.Set(key, cards, ["X"]);

        cache.Set(key, cards, Array.Empty<string>());

        Assert.True(cache.TryGetKnownMissingNames(key, out var missingNames));
        Assert.NotNull(missingNames);
        Assert.Empty(missingNames);
    }

    /// <summary>Pool keys stay stable regardless of input ordering.</summary>
    [Fact]
    public void ComputePoolKey_SameCardsDifferentOrder_ReturnsSameKey()
    {
        string first = CutLabResolvedCardCache.ComputePoolKey(
        [
            ("Mana Crypt", 1),
            ("Island", 3),
            ("Forest", 2),
        ]);

        string second = CutLabResolvedCardCache.ComputePoolKey(
        [
            ("Forest", 2),
            ("Mana Crypt", 1),
            ("Island", 3),
        ]);

        Assert.Equal(first, second);
    }

    /// <summary>Stored resolved-card payloads round-trip by pool key.</summary>
    [Fact]
    public void TryGet_AfterSet_ReturnsStoredCards()
    {
        var cache = new CutLabResolvedCardCache();
        string key = CutLabResolvedCardCache.ComputePoolKey([("Mana Crypt", 1), ("Island", 3)]);
        IReadOnlyList<ScryfallCardData> cards =
        [
            new ScryfallCardData
            {
                Name = "Mana Crypt",
                Cmc = 0,
                TypeLine = "Artifact",
                OracleText = "{T}: Add {C}{C}.",
            },
            new ScryfallCardData
            {
                Name = "Island",
                Cmc = 0,
                TypeLine = "Basic Land — Island",
                OracleText = "({T}: Add {U}.)",
                ProducedMana = ["U"],
            },
        ];

        cache.Set(key, cards);

        bool found = cache.TryGet(key, out var cachedCards);

        Assert.True(found);
        Assert.Same(cards, cachedCards);
    }

    /// <summary>Missing pool keys do not produce a payload.</summary>
    [Fact]
    public void TryGet_MissingKey_ReturnsFalse()
    {
        var cache = new CutLabResolvedCardCache();

        bool found = cache.TryGet("missing", out var cards);

        Assert.False(found);
        Assert.Null(cards);
    }

    /// <summary>Entries larger than the configured cache budget are not retained.</summary>
    [Fact]
    public void Set_EntryLargerThanSizeLimit_DoesNotRetainCards()
    {
        var cache = new CutLabResolvedCardCache(sizeLimitBytes: 10);
        string key = CutLabResolvedCardCache.ComputePoolKey([("Ancient Tomb", 1)]);
        IReadOnlyList<ScryfallCardData> cards =
        [
            new ScryfallCardData
            {
                Name = "Ancient Tomb",
                TypeLine = "Land",
                OracleText = "{T}: Add {C}{C}. Ancient Tomb deals 2 damage to you.",
            },
        ];

        cache.Set(key, cards);

        bool found = cache.TryGet(key, out var cachedCards);

        Assert.False(found);
        Assert.Null(cachedCards);
    }

    /// <summary>Storing beyond the configured budget causes the overflow write to miss.</summary>
    [Fact]
    public void Set_PastSizeLimit_DoesNotRetainOverflowEntry()
    {
        var cache = new CutLabResolvedCardCache(sizeLimitBytes: 140);
        string firstKey = CutLabResolvedCardCache.ComputePoolKey([("Island", 1)]);
        string secondKey = CutLabResolvedCardCache.ComputePoolKey([("Mountain", 1)]);
        IReadOnlyList<ScryfallCardData> firstCards =
        [
            new ScryfallCardData
            {
                Name = "A",
                TypeLine = "B",
                OracleText = new string('x', 20),
            },
        ];
        IReadOnlyList<ScryfallCardData> secondCards =
        [
            new ScryfallCardData
            {
                Name = "C",
                TypeLine = "D",
                OracleText = new string('y', 60),
            },
        ];

        cache.Set(firstKey, firstCards);
        cache.Set(secondKey, secondCards);

        bool secondFound = cache.TryGet(secondKey, out var cachedSecondCards);
        bool firstFound = cache.TryGet(firstKey, out var cachedFirstCards);

        Assert.False(secondFound);
        Assert.Null(cachedSecondCards);
        Assert.True(firstFound);
        Assert.Same(firstCards, cachedFirstCards);
    }

    /// <summary>Resolved-card and delta caches use separate backing MemoryCache instances.</summary>
    [Fact]
    public void Constructor_UsesDedicatedMemoryCacheInstance()
    {
        var resolvedCache = new CutLabResolvedCardCache();
        var deltaCache = new CutLabDeltaCache();

        var resolvedMemoryCache = Assert.IsType<MemoryCache>(GetPrivateCache(resolvedCache));
        var deltaMemoryCache = Assert.IsType<MemoryCache>(GetPrivateCache(deltaCache));

        Assert.NotSame(resolvedMemoryCache, deltaMemoryCache);
    }

    /// <summary>The cache budget reserves storage for the normalized-name lookup.</summary>
    [Fact]
    public void Set_SizeLimitFitsOnlyCardContent_DoesNotRetainLookupEntry()
    {
        IReadOnlyList<ScryfallCardData> cards = [new() { Name = "Arcane Signet" }];
        var cache = new CutLabResolvedCardCache(sizeLimitBytes: cards[0].Name.Length);
        string key = CutLabResolvedCardCache.ComputePoolKey([("Arcane Signet", 1)]);

        cache.Set(key, cards);

        Assert.False(cache.TryGetLookup(key, out var lookup));
        Assert.Null(lookup);
    }

    /// <summary>A lookup emits exactly one structured hit or miss event.</summary>
    [Theory]
    [InlineData(true, "hit")]
    [InlineData(false, "miss")]
    public void TryGetLookup_CacheConsultation_LogsOneOutcome(bool populate, string outcome)
    {
        var logger = new CapturingLogger<CutLabResolvedCardCache>();
        var cache = new CutLabResolvedCardCache(logger);
        string key = CutLabResolvedCardCache.ComputePoolKey([("Arcane Signet", 1)]);
        if (populate)
        {
            cache.Set(key, [new() { Name = "Arcane Signet" }]);
        }
        logger.Entries.Clear();

        Assert.Equal(populate, cache.TryGetLookup(key, out _));

        var entry = Assert.Single(logger.Entries);
        Assert.Contains(entry, value => value.Key == "Outcome" && Equals(value.Value, outcome));
    }

    /// <summary>A second lookup read preserves one event for the builder's consultation.</summary>
    [Fact]
    public void TryGetLookup_AfterLoggedReadWithLoggingDisabled_DoesNotDuplicateHit()
    {
        var logger = new CapturingLogger<CutLabResolvedCardCache>();
        var cache = new CutLabResolvedCardCache(logger);
        string key = CutLabResolvedCardCache.ComputePoolKey([("Arcane Signet", 1)]);
        cache.Set(key, [new() { Name = "Arcane Signet" }]);
        logger.Entries.Clear();

        Assert.True(cache.TryGet(key, out _));
        Assert.True(cache.TryGetLookup(key, out var lookup, logCacheEvent: false));

        Assert.NotNull(lookup);
        Assert.Contains("arcane signet", lookup.Keys);
        Assert.Contains(Assert.Single(logger.Entries), value => value.Key == "Outcome" && Equals(value.Value, "hit"));
    }

    private static object GetPrivateCache(object instance)
    {
        FieldInfo field = instance.GetType().GetField("_cache", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Expected private _cache field.");
        return field.GetValue(instance) ?? throw new InvalidOperationException("Expected non-null cache.");
    }
}
