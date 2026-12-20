namespace DeckFlow.Core.CutLab;

/// <summary>Named display thresholds that suppress Monte Carlo noise in delta rendering.</summary>
public static class CutLabNoiseFloor
{
    // Why: UI-SPEC A3 fixes the default percent-point noise floor at display time; Task 3 may tune
    // the number later, but the show/hide behavior stays the same.
    /// <summary>Default display threshold for percentage-point deltas.</summary>
    public const double PercentPoints = 1.5;

    // Why: UI-SPEC A3 fixes the default card-count noise floor at display time; Task 3 may tune the
    // number later, but the show/hide behavior stays the same.
    /// <summary>Default display threshold for card-count deltas.</summary>
    public const int Cards = 1;
}
