namespace DeckFlow.Core.Integration.Scryfall;

/// <summary>Resolves commander names through the shared fallback search.</summary>
public interface ICommanderCardSearch
{
    /// <summary>Resolves commander names using the shared fallback search.</summary>
    Task<IReadOnlyList<ScryfallCard>?> SearchFallbackCardsAsync(IReadOnlyList<string> cardNames, CancellationToken cancellationToken);
}
