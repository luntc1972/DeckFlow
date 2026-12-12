namespace DeckFlow.Web.Services;

/// <summary>The outcome of retrieving rulings for a Scryfall card.</summary>
/// <param name="IsAvailable">Whether retrieval succeeded, including when the card has no rulings.</param>
/// <param name="Rulings">The published date, source, and comment records returned by Scryfall.</param>
public sealed record ScryfallRulingsResult(bool IsAvailable, IReadOnlyList<ScryfallRuling> Rulings)
{
    internal static ScryfallRulingsResult Unavailable { get; } = new(false, []);
}
