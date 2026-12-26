namespace DeckFlow.Core.Goldfish;

/// <summary>Deck health measurements for one turn.</summary>
/// <param name="Turn">The turn number.</param>
/// <param name="GamesStillGoing">Games still going after the player finished this turn.</param>
/// <param name="LowManaShare">Share of games still going that were low on mana.</param>
/// <param name="ColorStuckShare">Share of games still going that were stuck on colors.</param>
/// <param name="FloodedShare">Share of games still going that were flooded.</param>
/// <param name="TopdeckingShare">Share of games still going that were topdecking.</param>
/// <param name="MeanUnspentMana">Mean unspent mana among games still going.</param>
/// <param name="MeanCardsSeen">Mean cards seen among games still going.</param>
/// <param name="ComboAssembledShare">Share of all games that had assembled a combo by this turn.</param>
/// <param name="ComboDrawsAloneShare">Share of all games that had drawn a combo by this turn using normal draws alone.</param>
public sealed record GoldfishHealthTurn(
    int Turn,
    int GamesStillGoing,
    double? LowManaShare,
    double? ColorStuckShare,
    double? FloodedShare,
    double? TopdeckingShare,
    double? MeanUnspentMana,
    double? MeanCardsSeen,
    double? ComboAssembledShare,
    double? ComboDrawsAloneShare);
