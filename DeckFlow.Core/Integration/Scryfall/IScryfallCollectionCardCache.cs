namespace DeckFlow.Core.Integration.Scryfall;

/// <summary>
/// Name and printing operations over the individual <c>cards/collection</c> result cache.
/// </summary>
public interface IScryfallCollectionCardCache : IScryfallCollectionNameCache
{
    /// <summary>Attempts to read a printing-identifier result; returns no result when the cache is disabled.</summary>
    /// <param name="setCode">The printing's set code.</param>
    /// <param name="collectorNumber">The printing's collector number.</param>
    /// <param name="card">The cached card for a positive entry, or <c>null</c> for a negative entry.</param>
    /// <returns><c>true</c> when an entry exists; <c>false</c> for a cache miss or a disabled cache.</returns>
    bool TryGetPrinting(string setCode, string collectorNumber, out ScryfallCard? card);

    /// <summary>Stores a successful printing-identifier result.</summary>
    /// <param name="setCode">The printing's set code.</param>
    /// <param name="collectorNumber">The printing's collector number.</param>
    /// <param name="card">The card Scryfall returned for the printing.</param>
    void SetPrintingPositive(string setCode, string collectorNumber, ScryfallCard card);
}
