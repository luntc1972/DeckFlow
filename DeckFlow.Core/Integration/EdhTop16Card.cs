namespace DeckFlow.Core.Integration;

/// <summary>
/// Card entry from an EDHTop16 main deck, preserving name and reported type bucket.
/// </summary>
public sealed class EdhTop16Card
{
    /// <summary>
    /// Card name as reported in the EDHTop16 decklist.
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// Type bucket reported for the card in the EDHTop16 decklist.
    /// </summary>
    public string Type { get; init; } = string.Empty;
}
