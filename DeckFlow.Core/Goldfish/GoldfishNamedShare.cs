namespace DeckFlow.Core.Goldfish;

/// <summary>A named card and its share of the applicable games.</summary>
/// <param name="Name">The card name.</param>
/// <param name="Share">The share of applicable games that counted the card.</param>
public sealed record GoldfishNamedShare(
    string Name,
    double Share);
