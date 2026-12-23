namespace DeckFlow.CLI.Agent;

/// <summary>Deck analysis metrics for a stored deck.</summary>
/// <param name="ResolvedCommanderName">Resolved commander name from the run catalog.</param>
/// <param name="PowerBand">Measured power band.</param>
/// <param name="SpeedBand">Measured speed band.</param>
/// <param name="ControlBand">Measured control band.</param>
/// <param name="ConsistencyBand">Measured consistency band.</param>
/// <param name="BracketNumber">Commander floor reported by MultiAxisScore.BracketNumber.</param>
/// <param name="ScoreAlignsBracket">Whether the score aligns with that bracket.</param>
/// <param name="Coverage">Scoring input coverage, or null for older evidence.</param>
public sealed record ObservedAnalysis(
    string? ResolvedCommanderName,
    int? PowerBand,
    int? SpeedBand,
    int? ControlBand,
    int? ConsistencyBand,
    int? BracketNumber,
    bool? ScoreAlignsBracket,
    ObservedAnalysisCoverage? Coverage = null);
