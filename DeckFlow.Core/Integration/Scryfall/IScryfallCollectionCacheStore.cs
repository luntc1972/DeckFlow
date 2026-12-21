namespace DeckFlow.Core.Integration.Scryfall;

/// <summary>
/// Host-supplied bounded storage for <see cref="ScryfallCollectionCache"/>. The policy decides keys,
/// lifetimes and sizes; the store only holds entries and enforces its own capacity.
/// </summary>
public interface IScryfallCollectionCacheStore
{
    /// <summary>Attempts to read an entry.</summary>
    /// <param name="key">The entry key.</param>
    /// <param name="value">The stored value when the entry exists.</param>
    /// <returns><c>true</c> when the entry exists and has not expired.</returns>
    bool TryGetValue(string key, out object? value);

    /// <summary>Stores an entry that expires after a relative duration and counts against the store's capacity.</summary>
    /// <param name="key">The entry key.</param>
    /// <param name="value">The value to store.</param>
    /// <param name="expiration">How long the entry lives, measured from now.</param>
    /// <param name="size">The entry's size in the store's capacity unit (characters for the default host store).</param>
    void Set(string key, object value, TimeSpan expiration, long size);
}
