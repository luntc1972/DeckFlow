namespace DeckFlow.Core.Manabase;

/// <summary>The land and acceleration keep schedule shared by both London mulligan models.</summary>
internal readonly record struct LondonMulliganKeepRule(int Keep, int Bottom, int LowLands, int HighLands, bool RampGate)
{
    private const double HighCurveBandLow = 2.75;
    private const double HighCurveBandHigh = 3.25;

    internal static int LastDepth(bool isSingleton) => isSingleton ? 3 : 2;

    internal static LondonMulliganKeepRule AtDepth(int depth, bool isSingleton)
    {
        // Commander grants one free redraw. Paid redraws keep six, then force a five.
        int paidDepth = isSingleton ? depth - 1 : depth;
        return paidDepth <= 0
            ? new(7, 0, 2, 5, true)
            : paidDepth == 1
                ? new(6, 1, 2, 5, false)
                : new(5, 2, 1, 4, false);
    }

    // An extreme printed cost should not dominate the keep band for an entire library.
    internal static double CapCurveManaValue(double manaValue) => Math.Min(manaValue, 7);

    internal static double HighCurveKeepProbability(double averageManaValue) =>
        Math.Clamp((averageManaValue - HighCurveBandLow) / (HighCurveBandHigh - HighCurveBandLow), 0, 1);

    internal bool Accepts(int lands, bool hasRamp, double highCurveKeepProbability, Random random)
    {
        // Keep the random draw ahead of any caller's color gate, even when that gate rejects the hand.
        bool highLandCountOk = true;
        if (Keep >= 6 && lands is 4 or 5)
        {
            highLandCountOk = highCurveKeepProbability >= 1
                || (highCurveKeepProbability > 0 && random.NextDouble() < highCurveKeepProbability);
        }

        return AcceptsBand(lands, hasRamp, highLandCountOk);
    }

    internal bool Accepts(int lands, bool hasRamp, double highCurveKeepProbability, double keepRoll)
        => AcceptsBand(lands, hasRamp, Keep < 6 || lands is not (4 or 5) || keepRoll < highCurveKeepProbability);

    private bool AcceptsBand(int lands, bool hasRamp, bool highLandCountOk)
        => lands >= LowLands && lands <= HighLands && highLandCountOk
            && (!RampGate || lands > LowLands || hasRamp);
}
