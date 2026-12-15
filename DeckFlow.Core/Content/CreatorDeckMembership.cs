namespace DeckFlow.Core.Content;

/// <summary>Identifies an account that lists a cached creator deck.</summary>
public sealed record CreatorDeckMembership
{
    /// <summary>Lowercase deck platform, such as archidekt or moxfield.</summary>
    public required string Platform { get; init; }

    /// <summary>Username of the account that lists the deck.</summary>
    public required string AccountUsername { get; init; }

    /// <summary>Platform deck id of the cached row.</summary>
    public required string DeckId { get; init; }
}
