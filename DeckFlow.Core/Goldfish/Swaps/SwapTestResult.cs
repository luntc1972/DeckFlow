namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Screening and confirmation results for a set of variants.</summary>
/// <param name="HeadlineTurn">Turn closest to a 50% solo win rate in the current deck's screen.</param>
/// <param name="OpponentDelay">First measurable rival delay, or null if none reached 10%.</param>
/// <param name="Screened">Screened headline differences keyed by variant ID.</param>
/// <param name="Confirmed">Confirmation measurements keyed by variant ID.</param>
public sealed record SwapTestResult(int HeadlineTurn, int? OpponentDelay, IReadOnlyDictionary<string, SwapDifference> Screened,
    IReadOnlyDictionary<string, SwapMeasurement> Confirmed);
