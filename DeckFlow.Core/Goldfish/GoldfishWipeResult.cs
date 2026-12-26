namespace DeckFlow.Core.Goldfish;

/// <summary>Outcomes of matched games that reached the creature wipe checkpoint.</summary>
/// <param name="Bracket">The bracket, or null for solo games.</param>
/// <param name="Games">Games that reached the checkpoint.</param>
/// <param name="NoCreaturesShare">Share with no creatures to lose.</param>
/// <param name="StoppedShare">Share that stopped the wipe among games with creatures.</param>
/// <param name="MeanCreaturesDestroyed">Average creatures removed by the sweep across counted games.</param>
/// <param name="MeanCardsInHand">Average cards in hand immediately after the wipe attempt.</param>
/// <param name="WinRateWithoutWipe">Win rate of the original games.</param>
/// <param name="WinRateWithWipe">Win rate of the wiped twins.</param>
/// <param name="RegainedPowerShare">Share that recovered their prior power among games that lost creatures.</param>
/// <param name="MedianTurnsToRegainPower">First later turn count by which half of games that lost creatures recovered, if reached.</param>
/// <param name="WonWithoutRegainingPowerShare">Share that won without recovering among games that lost creatures.</param>
public sealed record GoldfishWipeResult(
    int? Bracket,
    int Games,
    double? NoCreaturesShare,
    double? StoppedShare,
    double? MeanCreaturesDestroyed,
    double? MeanCardsInHand,
    double? WinRateWithoutWipe,
    double? WinRateWithWipe,
    double? RegainedPowerShare,
    int? MedianTurnsToRegainPower,
    double? WonWithoutRegainingPowerShare);
