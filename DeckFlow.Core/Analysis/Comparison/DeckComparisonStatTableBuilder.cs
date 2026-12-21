using System.Globalization;
using DeckFlow.Core.Analysis.Comparison;

namespace DeckFlow.Core.Analysis.Comparison;

/// <summary>
/// Builds the display-ready deck comparison statistics table.
/// </summary>
internal static class DeckComparisonStatTableBuilder
{
    internal static DeckComparisonStatTable Build(
        string deckALabel,
        DeckComparisonDeckStats deckA,
        string deckBLabel,
        DeckComparisonDeckStats deckB)
    {
        return new DeckComparisonStatTable(deckALabel, deckBLabel,
        [
            CountRow("Cards (main deck)", deckA.Cards, deckB.Cards),
            CountRow("Lands", deckA.Lands, deckB.Lands),
            CountRow("Ramp", deckA.Ramp, deckB.Ramp),
            CountRow("Fast mana", deckA.FastMana, deckB.FastMana),
            CountRow("Draw", deckA.Draw, deckB.Draw),
            CountRow("Tutors", deckA.Tutors, deckB.Tutors),
            CountRow("Counterspells", deckA.Counterspells, deckB.Counterspells),
            CountRow("Spot removal", deckA.SpotRemoval, deckB.SpotRemoval),
            CountRow("Board wipes", deckA.Wipes, deckB.Wipes),
            CountRow("Protection", deckA.Protection, deckB.Protection),
            CountRow("Recursion", deckA.Recursion, deckB.Recursion),
            CountRow("Closing power", deckA.ClosingPower, deckB.ClosingPower),
            CountRow("Combos", deckA.Combos, deckB.Combos),
            CountRow("Creatures", deckA.Creatures, deckB.Creatures),
            AverageManaValueRow("Avg MV (nonland)", deckA.AverageManaValue, deckB.AverageManaValue),
            CountRow("MV 0-1 (nonland)", deckA.CurveZeroToOneNonland, deckB.CurveZeroToOneNonland),
            CountRow("MV 2", deckA.CurveTwo, deckB.CurveTwo),
            CountRow("MV 3", deckA.CurveThree, deckB.CurveThree),
            CountRow("MV 4", deckA.CurveFour, deckB.CurveFour),
            CountRow("MV 5+", deckA.CurveFivePlus, deckB.CurveFivePlus)
        ]);
    }

    private static DeckComparisonStatRow CountRow(string label, int a, int b)
        => new(label,
            a.ToString(CultureInfo.InvariantCulture),
            b.ToString(CultureInfo.InvariantCulture),
            ((long)b - a).ToString("+0;-0;0", CultureInfo.InvariantCulture));

    private static DeckComparisonStatRow AverageManaValueRow(string label, decimal a, decimal b)
        => new(label,
            a.ToString("0.00", CultureInfo.InvariantCulture),
            b.ToString("0.00", CultureInfo.InvariantCulture),
            (b - a).ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture));
}
