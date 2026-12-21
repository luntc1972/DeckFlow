namespace DeckFlow.Core.Analysis.Comparison;

/// <summary>
/// Raw statistics for one deck in the comparison.
/// </summary>
internal sealed record DeckComparisonDeckStats(
    int Cards = 0,
    int Lands = 0,
    int Ramp = 0,
    int FastMana = 0,
    int Draw = 0,
    int Tutors = 0,
    int Counterspells = 0,
    int SpotRemoval = 0,
    int Wipes = 0,
    int Protection = 0,
    int Recursion = 0,
    int ClosingPower = 0,
    int Combos = 0,
    int Creatures = 0,
    decimal AverageManaValue = 0,
    int CurveZeroToOneNonland = 0,
    int CurveTwo = 0,
    int CurveThree = 0,
    int CurveFour = 0,
    int CurveFivePlus = 0);
