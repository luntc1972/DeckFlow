namespace DeckFlow.Core.Goldfish;

/// <summary>Threat analysis for one deck.</summary>
/// <param name="StepOneWinRate">Win rate in the discovery games.</param>
/// <param name="Confirmed">Confirmed opposing cards, in discovery rank order.</param>
/// <param name="Dropped">Candidates that failed confirmation.</param>
/// <param name="NotEnoughGames">Candidates whose game ranges ran out.</param>
/// <param name="Exclusions">Cards excluded from consideration in this deck.</param>
public sealed record TableThreatSeat(
    double StepOneWinRate,
    IReadOnlyList<TableConfirmedThreat> Confirmed,
    int Dropped,
    int NotEnoughGames,
    TableThreatExclusions Exclusions);
