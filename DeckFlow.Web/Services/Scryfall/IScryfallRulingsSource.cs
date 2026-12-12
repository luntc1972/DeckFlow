namespace DeckFlow.Web.Services;

/// <summary>Provides structured rulings for a canonical Scryfall card ID.</summary>
public interface IScryfallRulingsSource
{
    /// <summary>Retrieves the published rulings for a card.</summary>
    /// <param name="scryfallId">The card's canonical Scryfall GUID.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The available rulings, or an unavailable result if retrieval fails.</returns>
    Task<ScryfallRulingsResult> GetRulingsAsync(string scryfallId, CancellationToken cancellationToken = default);
}
