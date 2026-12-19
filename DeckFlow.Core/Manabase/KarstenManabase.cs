namespace DeckFlow.Core.Manabase;

/// <summary>
/// Advisory cEDH land-baseline inputs resolved by the Web layer and threaded into Core without
/// exposing commander-name matching here.
/// </summary>
public readonly record struct CedhLandContext(double? BaselineMean, int BaselineN, bool Enabled, double? BaselineSd = null, string? BaselineMonth = null)
{
    /// <summary>Disabled/default context: preserves the historic cEDH flat-28 floor behavior.</summary>
    public static readonly CedhLandContext Disabled = new(null, 0, false);
}

/// <summary>
/// Frank Karsten's mana-base math: the land-count-vs-curve regression and the
/// colored-source requirement for a given pip pattern, reproduced from
/// "How Many Sources Do You Need to Consistently Cast Your Spells? A 2022 Update".
/// </summary>
/// <remarks>
/// The source requirement is computed directly from the conditional hypergeometric model
/// Karsten describes — P(at least N colored sources AND at least M lands by turn M) divided
/// by P(at least M lands by turn M) — rather than hard-coding his published tables. This
/// keeps the numbers self-consistent for arbitrary deck/land counts; it lands within ~1–2
/// sources of his tables, which additionally bake in a London-mulligan model not modeled here.
/// </remarks>
public static class KarstenManabase
{
    // Karsten's published 60-card land-count regression (interior = intercept + slope·MV) and the
    // credit coefficients, as shared named constants. Both SingletonLandTarget (which scales the
    // interior by deck size) and SixtyCardLandTarget reference these so the two can never diverge
    // again — the H5 bug was exactly a hand-copied interior that had silently drifted (32.65 +
    // 3.16·MV = these pre-multiplied by 5/3). One edit here if Karsten republishes.
    private const double LandIntercept = 19.59;
    private const double LandMvSlope = 1.90;
    private const double RampDrawCredit = 0.28;
    /// <summary>Safety floor for the enabled cEDH recalibration path.</summary>
    public const double CedhSafetyFloor = 22.0;

    /// <summary>Historic safety floor for the disabled cEDH path.</summary>
    public const double CedhDisabledFloor = 28.0;

    /// <summary>Land offset subtracted from the singleton curve when cEDH recalibration is enabled.</summary>
    // Why: Re-fit after the conditional-Mox change (487f2729). On 3,768 decks in 2026-12,
    // 22.6% were under target, or 10.6% with ritual credit.
    public const double CedhCurveOffset = 5.5;

    /// <summary>Historic land offset subtracted from the singleton curve when cEDH recalibration is disabled.</summary>
    public const double CedhDisabledCurveOffset = 3.5;

    private const double CedhTargetCeiling = 45.0;
    private const double CedhBaselineBlendWeight = 0.5;
    private const double RitualLandCreditWeight = 0.5;
    private const double RitualLandCreditCap = 3.0;
    private const double ScrySourceCreditPerCopy = 0.2;

    /// <summary>
    /// Recommended land count for a singleton / Commander deck (Karsten's regression fit).
    /// </summary>
    /// <param name="totalCards">Deck size including commanders (typically 100).</param>
    /// <param name="commanderCount">Number of commanders (1, or 2 for partners/backgrounds).</param>
    /// <param name="averageManaValue">Mean mana value of the non-land cards.</param>
    /// <param name="rampAndDrawUnderThree">Count of ramp/card-draw spells of mana value 2 or less.</param>
    /// <param name="fastMana">Count of 0-cost mana artifacts (Lotus, Moxen). Sol Ring ≈ 0.8.</param>
    public static double SingletonLandTarget(
        int totalCards,
        int commanderCount,
        double averageManaValue,
        double rampAndDrawUnderThree,
        double fastMana = 0)
    {
        double scale = (totalCards - commanderCount) / 60.0;
        double interior = LandIntercept + (LandMvSlope * averageManaValue) + (0.27 * commanderCount);
        return (scale * interior)
            - (RampDrawCredit * rampAndDrawUnderThree)
            - fastMana
            - 1.35;
    }

    /// <summary>Selects <see cref="CedhCurveOffset"/> when recalibration is enabled and
    /// <see cref="CedhDisabledCurveOffset"/> otherwise.</summary>
    public static double CedhCurveOffsetFor(bool enabled) => enabled ? CedhCurveOffset : CedhDisabledCurveOffset;

    /// <summary>
    /// Competitive (cEDH) land target. The default disabled context subtracts
    /// <see cref="CedhDisabledCurveOffset"/> from the singleton target and applies
    /// <see cref="CedhDisabledFloor"/>. With recalibration enabled, the target starts at singleton
    /// minus <see cref="CedhCurveOffset"/> with <see cref="CedhSafetyFloor"/> and an optional
    /// midpoint nudge toward the commander's real meta land mean when the
    /// baseline sample is deep enough. Fast mana / rocks are already credited inside
    /// <see cref="SingletonLandTarget"/>.
    /// </summary>
    internal static double CedhLandTarget(
        int totalCards,
        int commanderCount,
        double averageManaValue,
        double rampAndDrawUnderThree,
        double fastMana = 0)
        => CedhLandTarget(
            totalCards,
            commanderCount,
            averageManaValue,
            rampAndDrawUnderThree,
            fastMana,
            CedhLandContext.Disabled);

    /// <summary>Nominal cEDH ritual land credit for <paramref name="netPositiveRitualCount"/> rituals: 0.5 per ritual, capped at 3.0.</summary>
    public static double RitualLandCreditAmount(int netPositiveRitualCount) =>
        netPositiveRitualCount <= 0 ? 0.0 : Math.Min(RitualLandCreditCap, netPositiveRitualCount * RitualLandCreditWeight);

    /// <summary>Nominal any-color source credit for cheap scry spell copies: 0.2 per copy.</summary>
    public static double ScrySourceCreditAmount(int copies) => copies <= 0 ? 0.0 : copies * ScrySourceCreditPerCopy;

    /// <summary>
    /// Competitive (cEDH) land target with optional July 2026 baseline inputs. The safety floor and
    /// baseline blend weight are explicit calibration knobs for post-ship tuning.
    /// </summary>
    public static double CedhLandTarget(
        int totalCards,
        int commanderCount,
        double averageManaValue,
        double rampAndDrawUnderThree,
        double fastMana,
        CedhLandContext context,
        int netPositiveRitualCount = 0,
        bool ritualLandCredit = false)
        => CedhLandTarget(
            totalCards,
            commanderCount,
            averageManaValue,
            rampAndDrawUnderThree,
            fastMana,
            context,
            netPositiveRitualCount,
            ritualLandCredit,
            out _);

    /// <summary>
    /// Competitive (cEDH) land target that also reports the nominal ritual land credit it applied
    /// (0 when the credit did not fire). This out value is the single source for display surfaces,
    /// so the breakdown can never claim a credit the target math didn't subtract.
    /// </summary>
    public static double CedhLandTarget(
        int totalCards,
        int commanderCount,
        double averageManaValue,
        double rampAndDrawUnderThree,
        double fastMana,
        CedhLandContext context,
        int netPositiveRitualCount,
        bool ritualLandCredit,
        out double appliedRitualLandCredit)
    {
        appliedRitualLandCredit = 0.0;
        double singleton = SingletonLandTarget(
            totalCards,
            commanderCount,
            averageManaValue,
            rampAndDrawUnderThree,
            fastMana);

        if (!context.Enabled)
        {
            return Math.Max(CedhDisabledFloor, singleton - CedhCurveOffsetFor(context.Enabled));
        }

        double curveTarget = singleton - CedhCurveOffsetFor(context.Enabled);
        double mean = context.BaselineMean.GetValueOrDefault();
        bool useBaseline = context.BaselineN >= 10
            && context.BaselineMean.HasValue
            && double.IsFinite(mean)
            && mean is >= 10.0 and <= 60.0;

        double target = useBaseline
            ? curveTarget - (CedhBaselineBlendWeight * (curveTarget - mean))
            : curveTarget;

        if (ritualLandCredit && netPositiveRitualCount > 0)
        {
            appliedRitualLandCredit = RitualLandCreditAmount(netPositiveRitualCount);
            target -= appliedRitualLandCredit;
        }

        return Math.Clamp(target, CedhSafetyFloor, CedhTargetCeiling);
    }

    /// <summary>
    /// Recommended land count for a 60-card constructed deck (Karsten's regression fit).
    /// </summary>
    /// <remarks>
    /// Karsten's published 60-card regression: 19.59 + 1.90·MV (the same interior that
    /// <see cref="SingletonLandTarget"/> scales by deck size). This previously shipped the
    /// 100-card-scaled constants (32.65 + 3.16·MV = the interior pre-multiplied by 5/3),
    /// inflating every non-singleton land target by ~66% (efficacy R2 finding H5).
    /// </remarks>
    public static double SixtyCardLandTarget(
        double averageManaValue,
        double rampAndDrawUnderThree,
        double fastMana = 0)
    {
        return LandIntercept
            + (LandMvSlope * averageManaValue)
            - (RampDrawCredit * rampAndDrawUnderThree)
            - fastMana;
    }

    /// <summary>
    /// Karsten's consistency target for a spell of mana value <paramref name="manaValue"/>:
    /// (89 + M)% — 90% for one-drops rising to 96% for seven-drops.
    /// </summary>
    public static double ConsistencyThreshold(int manaValue)
    {
        int pct = 89 + Math.Max(1, manaValue);
        return Math.Clamp(pct / 100.0, 0.0, 0.99);
    }

    /// <summary>
    /// Cards seen by turn <paramref name="turn"/> assuming a 7-card opener.
    /// On the play you skip the first draw step; on the draw you do not.
    /// </summary>
    public static int CardsSeenByTurn(int turn, bool onPlay)
        => 7 + (onPlay ? turn - 1 : turn);

    /// <summary>
    /// Conditional probability of having at least <paramref name="pips"/> sources of a color
    /// by turn <paramref name="manaValue"/>, given at least <paramref name="manaValue"/> lands
    /// were drawn — exactly the metric Karsten's tables report.
    /// </summary>
    /// <param name="deckSize">Cards in the library (exclude commanders in the command zone).</param>
    /// <param name="totalLands">Total lands in the library.</param>
    /// <param name="colorSources">Lands (or partial sources) producing the color in question.</param>
    /// <param name="pips">Colored pips of that color in the cost.</param>
    /// <param name="manaValue">The spell's mana value — also the turn it is cast on curve.</param>
    /// <param name="onPlay">True for on-the-play draw counts.</param>
    public static double CastConsistency(
        int deckSize,
        int totalLands,
        int colorSources,
        int pips,
        int manaValue,
        bool onPlay = true)
    {
        if (pips <= 0)
        {
            // No colored requirement. This is the conditional metric (already given the land
            // drop was hit), so the color condition is trivially satisfied → 1.0.
            return 1.0;
        }

        int draws = CardsSeenByTurn(manaValue, onPlay);
        int otherLands = totalLands - colorSources;
        int nonland = deckSize - totalLands;

        double pLandsEnough = Hypergeometric.AtLeast(deckSize, totalLands, draws, manaValue);
        if (pLandsEnough <= 0.0)
        {
            return 0.0;
        }

        // P(sources >= pips AND lands >= M): triple-category (sources, other lands, nonland).
        double logDenomDraw = Hypergeometric.LogChoose(deckSize, draws);
        double joint = 0.0;
        int maxS = Math.Min(colorSources, draws);
        for (int s = pips; s <= maxS; s++)
        {
            int maxO = Math.Min(otherLands, draws - s);
            for (int o = 0; o <= maxO; o++)
            {
                if (s + o < manaValue)
                {
                    continue;
                }

                int rest = draws - s - o;
                if (rest < 0 || rest > nonland)
                {
                    continue;
                }

                double logTerm = Hypergeometric.LogChoose(colorSources, s)
                    + Hypergeometric.LogChoose(otherLands, o)
                    + Hypergeometric.LogChoose(nonland, rest)
                    - logDenomDraw;
                joint += Math.Exp(logTerm);
            }
        }

        return Math.Clamp(joint / pLandsEnough, 0.0, 1.0);
    }

    /// <summary>
    /// Minimum colored sources required to cast a <paramref name="pips"/>-pip spell of mana
    /// value <paramref name="manaValue"/> on curve at Karsten's (89 + M)% threshold.
    /// Returns <paramref name="totalLands"/> if even an all-on-color base falls short.
    /// </summary>
    public static int SourcesNeeded(
        int deckSize,
        int totalLands,
        int pips,
        int manaValue,
        bool onPlay = true)
    {
        double threshold = ConsistencyThreshold(manaValue);
        for (int sources = pips; sources <= totalLands; sources++)
        {
            if (CastConsistency(deckSize, totalLands, sources, pips, manaValue, onPlay) >= threshold)
            {
                return sources;
            }
        }

        return totalLands;
    }

}
