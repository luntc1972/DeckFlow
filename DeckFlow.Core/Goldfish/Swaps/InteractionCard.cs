namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>A card's interaction profile.</summary>
/// <param name="Name">Resolved card name.</param>
/// <param name="Jobs">Interaction jobs the card performs.</param>
/// <param name="Hits">Objects the card can answer.</param>
/// <param name="ManaValue">Mana value used for comparison.</param>
/// <param name="CanBeFree">Whether a stated condition allows casting without paying mana.</param>
/// <param name="InstantSpeed">Whether the card can be played at instant speed.</param>
/// <param name="Reusable">Whether a permanent can repeat one of its interaction abilities.</param>
/// <param name="FromOwner">Whether the jobs and hits were supplied by the owner.</param>
public sealed record InteractionCard(string Name, InteractionJob Jobs, InteractionTarget Hits,
    double ManaValue, bool CanBeFree, bool InstantSpeed, bool Reusable, bool FromOwner)
{
    /// <summary>The restriction on countering spells, or null when unrestricted.</summary>
    public string? CounterLimit { get; init; }
}
