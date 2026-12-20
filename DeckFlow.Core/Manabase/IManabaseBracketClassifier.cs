namespace DeckFlow.Core.Manabase;

/// <summary>Classifies a deck's bracket floor for automatic mana-base bracket selection.</summary>
public interface IManabaseBracketClassifier
{
    /// <summary>Returns the classified bracket floor for the deck.</summary>
    /// <param name="deckSource">The exact deck source the caller submitted.</param>
    /// <param name="deckName">Optional deck name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The unclamped classified floor.</returns>
    Task<int> ClassifyFloorAsync(string deckSource, string? deckName, CancellationToken cancellationToken);
}
