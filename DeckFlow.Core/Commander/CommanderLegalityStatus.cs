namespace DeckFlow.Core.Commander;

/// <summary>Defines Scryfall legality statuses for the Commander format.</summary>
public static class CommanderLegalityStatus
{
    /// <summary>The card is legal in Commander.</summary>
    public const string Legal = "legal";

    /// <summary>The card is banned in Commander.</summary>
    public const string Banned = "banned";

    /// <summary>The card is not legal in Commander.</summary>
    public const string NotLegal = "not_legal";
}
