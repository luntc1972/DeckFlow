namespace DeckFlow.Core.Loading;

/// <summary>Loads commander deck entries from a URL or pasted export text.</summary>
public interface IDeckCommanderLoader
{
    /// <summary>Loads a deck from a URL or pasted export text.</summary>
    Task<DeckSourceLoadResult> LoadFromSourceAsync(
        string deckSource,
        UnrecognizedPasteBehavior unrecognizedBehavior = UnrecognizedPasteBehavior.ThrowNotRecognized,
        CancellationToken cancellationToken = default);
}
