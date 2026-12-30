namespace DeckFlow.Core.Goldfish;

/// <summary>Deck health measured over the extra solo games.</summary>
/// <param name="Games">Number of solo games played.</param>
/// <param name="FirstCountedTurn">First turn used for per-game shares.</param>
/// <param name="EligibleGames">Games with a recorded turn at or after the first counted turn.</param>
/// <param name="Turns">Measurements for turns 1 through 12.</param>
/// <param name="LowManaShare">Share of eligible games low on mana at least once.</param>
/// <param name="RepeatedLowManaShare">Share of eligible games low on mana on at least two turns.</param>
/// <param name="ColorStuckShare">Share of eligible games stuck on colors at least once.</param>
/// <param name="ColorStuckOnlyShare">Share of eligible games stuck on colors and never low on mana.</param>
/// <param name="FloodedShare">Share of eligible games flooded at least once.</param>
/// <param name="RepeatedFloodedShare">Share of eligible games flooded on at least two turns.</param>
/// <param name="TopdeckingShare">Share of eligible games topdecking at least once.</param>
/// <param name="MedianFirstTopdeckTurn">Median first counted topdecking turn among games that topdecked.</param>
/// <param name="MeanTopdeckTurns">Mean counted topdecking turns among games that topdecked.</param>
/// <param name="ColorStuckCards">Up to five cards most often stuck on colors.</param>
/// <param name="MissingComboPieces">Up to five pieces most often missing from near-combos on turn 10.</param>
/// <param name="MissingComboGames">Games still going on turn 10 whose closest combo lacked exactly one card and that had never assembled a combo.</param>
/// <param name="HasSupportedCombo">Whether the deck has a supported combo attempt.</param>
public sealed record GoldfishHealth(
    int Games,
    int FirstCountedTurn,
    int EligibleGames,
    IReadOnlyList<GoldfishHealthTurn> Turns,
    double? LowManaShare,
    double? RepeatedLowManaShare,
    double? ColorStuckShare,
    double? ColorStuckOnlyShare,
    double? FloodedShare,
    double? RepeatedFloodedShare,
    double? TopdeckingShare,
    double? MedianFirstTopdeckTurn,
    double? MeanTopdeckTurns,
    IReadOnlyList<GoldfishNamedShare> ColorStuckCards,
    IReadOnlyList<GoldfishNamedShare> MissingComboPieces,
    int MissingComboGames,
    bool HasSupportedCombo)
{
    /// <summary>Creature wipe results for solo games and each main bracket.</summary>
    public IReadOnlyList<GoldfishWipeResult> Wipes { get; init; } = [];

    /// <summary>Converts the count into a share when there are games to measure.</summary>
    internal static double? Share(int count, int games) => games == 0 ? null : (double)count / games;
}
