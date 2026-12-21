using DeckFlow.Core.Integration.Scryfall;
using DeckFlow.Web.Services.FeatureFlags;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using DeckFlow.Core.Integration;

namespace DeckFlow.Web.Services.Scryfall;

/// <summary>
/// Process-local cache of individual <c>cards/collection</c> results. Forwards to the Core
/// <see cref="ScryfallCollectionCache"/> policy over a bounded <see cref="MemoryCache"/>.
/// </summary>
public sealed class ScryfallCollectionCardCache : IScryfallCollectionCardCache
{
    private const string FlagKey = "service.scryfall-collection-cache.enabled";
    internal const long StatisticsLogInterval = ScryfallCollectionCache.StatisticsLogInterval;
    private readonly ScryfallCollectionCache _policy;

    /// <summary>
    /// Creates a bounded collection-result cache.
    /// </summary>
    public ScryfallCollectionCardCache(IFeatureFlagCache? featureFlags = null, ILogger<ScryfallCollectionCardCache>? logger = null)
        : this(ScryfallCollectionCache.DefaultCapacityChars, featureFlags, logger)
    {
    }

    internal ScryfallCollectionCardCache(int capacityChars, IFeatureFlagCache? featureFlags = null, ILogger<ScryfallCollectionCardCache>? logger = null)
        : this(capacityChars, TimeProvider.System, featureFlags, logger)
    {
    }

    internal ScryfallCollectionCardCache(int capacityChars, TimeProvider timeProvider, IFeatureFlagCache? featureFlags = null, ILogger<ScryfallCollectionCardCache>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _policy = new ScryfallCollectionCache(
            new MemoryCacheStore(capacityChars, timeProvider),
            featureFlags is null ? null : () => featureFlags.IsEnabled(FlagKey),
            logger ?? NullLogger<ScryfallCollectionCardCache>.Instance);
    }

    /// <summary>Attempts to read a name-identifier result; returns no result when the cache flag is off.</summary>
    public bool TryGetName(string identifier, out ScryfallCard? card) => _policy.TryGetName(identifier, out card);

    /// <summary>Stores a successful name-identifier result when the cache flag is on.</summary>
    public void SetNamePositive(string identifier, ScryfallCard card) => _policy.SetNamePositive(identifier, card);

    /// <summary>Stores an explicitly returned name-identifier collection miss when the cache flag is on.</summary>
    public void SetNameCollectionMiss(string identifier) => _policy.SetNameCollectionMiss(identifier);

    /// <summary>Attempts to read a printing-identifier result; returns no result when the cache flag is off.</summary>
    public bool TryGetPrinting(string setCode, string collectorNumber, out ScryfallCard? card)
        => _policy.TryGetPrinting(setCode, collectorNumber, out card);

    /// <summary>Stores a successful printing-identifier result when the cache flag is on.</summary>
    public void SetPrintingPositive(string setCode, string collectorNumber, ScryfallCard card)
        => _policy.SetPrintingPositive(setCode, collectorNumber, card);

    /// <summary>Returns a thread-safe snapshot of cache activity and the current flag state.</summary>
    public ScryfallCollectionCacheStatistics GetStatistics() => _policy.GetStatistics();

    /// <summary>Backs the Core policy with a size-limited <see cref="MemoryCache"/>.</summary>
    private sealed class MemoryCacheStore : IScryfallCollectionCacheStore
    {
        private readonly MemoryCache _cache;

        public MemoryCacheStore(int capacityChars, TimeProvider timeProvider)
        {
            _cache = new MemoryCache(new MemoryCacheOptions
            {
                Clock = new TimeProviderSystemClock(timeProvider),
                SizeLimit = capacityChars,
            });
        }

        public bool TryGetValue(string key, out object? value) => _cache.TryGetValue(key, out value);

        public void Set(string key, object value, TimeSpan expiration, long size)
            => _cache.Set(key, value, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = expiration,
                Size = size,
            });
    }

    /// <summary>Adapts the injected time provider to the memory cache clock for deterministic expiration tests.</summary>
    private sealed class TimeProviderSystemClock(TimeProvider timeProvider) : ISystemClock
    {
        public DateTimeOffset UtcNow => timeProvider.GetUtcNow();
    }
}
