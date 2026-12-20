using DeckFlow.Core.Normalization;

namespace DeckFlow.Core.CutLab;

/// <summary>Computes the deterministic cache key for a Cut Lab working pool.</summary>
public static class CutLabPoolKey
{
    /// <summary>Computes the canonical pool key for a multiset of card names and quantities.</summary>
    /// <param name="pool">The working-pool name and quantity pairs.</param>
    /// <returns>A lowercase SHA-256 pool hash.</returns>
    public static string Compute(IReadOnlyList<(string Name, int Quantity)> pool)
    {
        ArgumentNullException.ThrowIfNull(pool);

        var normalized = pool
            .Select(entry => new PoolKeyEntry(CutLabCardNames.Normalize(entry.Name), entry.Quantity))
            .OrderBy(entry => entry.Name, StringComparer.Ordinal)
            .ThenBy(entry => entry.Quantity)
            .ToArray();

        return CanonicalCacheKey.Compute(normalized);
    }

    /// <summary>Computes the canonical pool key for Cut Lab working-pool cards.</summary>
    /// <param name="pool">The working-pool cards to hash by name and quantity.</param>
    /// <returns>A lowercase SHA-256 pool hash.</returns>
    public static string Compute(IReadOnlyList<CutLabPoolCard> pool)
    {
        ArgumentNullException.ThrowIfNull(pool);

        return Compute(pool.Select(card => (card.Name, card.Quantity)).ToArray());
    }

    /// <summary>Contributes a normalized card name and quantity to a deterministic Cut Lab pool cache key.</summary>
    private sealed record PoolKeyEntry(string Name, int Quantity);
}
