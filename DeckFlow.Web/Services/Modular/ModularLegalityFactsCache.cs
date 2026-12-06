using DeckFlow.Core.Modular;
using DeckFlow.Web.Services.Scryfall;
using Microsoft.Extensions.Caching.Memory;

namespace DeckFlow.Web.Services.Modular;

/// <summary>Stores bounded, final legality facts and explicit not-found results.</summary>
internal sealed class ModularLegalityFactsCache(TimeProvider timeProvider)
{
    /// <summary>Maximum number of retained entries.</summary>
    internal const int MaxEntries = 20_000;

    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = MaxEntries });

    /// <summary>Number of retained entries.</summary>
    internal int Count => _cache.Count;

    /// <summary>Returns an unexpired result, including null for an explicit not-found.</summary>
    public bool TryGet(string key, out ModularCardLegalityFacts? facts)
    {
        if (_cache.TryGetValue(key, out Entry? entry) && entry is not null)
        {
            if (timeProvider.GetUtcNow() < entry.Expiry)
            {
                facts = entry.Facts;
                return true;
            }

            _cache.Remove(key);
        }

        facts = null;
        return false;
    }

    /// <summary>Stores a complete set of resolved facts.</summary>
    public void SetPositive(string key, ModularCardLegalityFacts facts)
        => Set(key, facts, CachedNameResolution.PositiveCacheTtl);

    /// <summary>Stores an explicit upstream not-found result.</summary>
    public void SetNegative(string key)
        => Set(key, null, CachedNameResolution.NegativeCacheTtl);

    private void Set(string key, ModularCardLegalityFacts? facts, TimeSpan ttl)
    {
        _cache.Set(key, new Entry(facts, timeProvider.GetUtcNow() + ttl), new MemoryCacheEntryOptions
        {
            Size = 1,
            AbsoluteExpirationRelativeToNow = ttl,
        });
    }

    private sealed record Entry(ModularCardLegalityFacts? Facts, DateTimeOffset Expiry);
}
