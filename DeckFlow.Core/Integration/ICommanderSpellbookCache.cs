namespace DeckFlow.Core.Integration;

/// <summary>
/// Typed cache with absolute expiration used by the Commander Spellbook lookup.
/// </summary>
public interface ICommanderSpellbookCache
{
    /// <summary>Returns true when <paramref name="key"/> holds a value of type <typeparamref name="T"/>.</summary>
    /// <typeparam name="T">The cached value type.</typeparam>
    /// <param name="key">The cache key.</param>
    /// <param name="value">The cached value when found.</param>
    bool TryGetValue<T>(string key, out T? value);

    /// <summary>Stores <paramref name="value"/> under <paramref name="key"/> until the absolute expiration elapses.</summary>
    /// <typeparam name="T">The cached value type.</typeparam>
    /// <param name="key">The cache key.</param>
    /// <param name="value">The value to cache.</param>
    /// <param name="expiration">Time from now until the entry expires.</param>
    void Set<T>(string key, T value, TimeSpan expiration);
}
