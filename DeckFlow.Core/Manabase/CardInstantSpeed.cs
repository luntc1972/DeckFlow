namespace DeckFlow.Core.Manabase;

/// <summary>Identifies cards that qualify as instant-speed interaction.</summary>
public static class CardInstantSpeed
{
    private static readonly string[] InstantSpeedKeywords = ["Flash", "Channel"];

    /// <summary>Checks every face's type line and the card's Scryfall keywords.</summary>
    public static bool IsInstantSpeed(IEnumerable<string?> faceTypeLines, IEnumerable<string>? keywords)
    {
        // Why: cEDH interaction generally means instants or cards with Flash or Channel.
        return faceTypeLines.Any(typeLine => typeLine?.Contains("Instant", StringComparison.OrdinalIgnoreCase) == true)
            || keywords?.Any(keyword => InstantSpeedKeywords.Contains(keyword, StringComparer.OrdinalIgnoreCase)) == true;
    }
}
