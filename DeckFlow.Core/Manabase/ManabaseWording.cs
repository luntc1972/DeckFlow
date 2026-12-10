using System.Globalization;

namespace DeckFlow.Core.Manabase;

/// <summary>
/// Shared user-facing wording helpers for advisory manabase counts.
/// </summary>
public static class ManabaseWording
{
    /// <summary>Shared wording for an automatically detected bracket, without surrounding punctuation.</summary>
    public const string AutoDetected = "auto-detected";

    /// <summary>Returns the shared bracket label for CLI and web community baseline surfaces.</summary>
    public static string BracketLabel(int bracket) => bracket is >= 2 and <= 5
        ? string.Create(CultureInfo.InvariantCulture, $"B{bracket} {ManabaseCommunityBaseline.BracketName(bracket)}")
        : string.Create(CultureInfo.InvariantCulture, $"B{bracket}");

    /// <summary>
    /// Convert a fractional advisory shortfall into the displayed "~N" count shown on manabase surfaces.
    /// </summary>
    public static int ApproximateCount(double value) =>
        Math.Max(1, (int)Math.Round(value, MidpointRounding.AwayFromZero));

    /// <summary>
    /// Return the singular or plural form for a counted noun.
    /// </summary>
    public static string Pluralize(string singular, int count) => count == 1 ? singular : singular + "s";

    /// <summary>Format surviving under-supported cards, with structural misses or an optional population noun.</summary>
    public static string UnderSupportedPopulation(int survivingCount, int total, int structuralCount, string? noun = null) =>
        structuralCount > 0
            ? $"{survivingCount} of {total} under-supported (+{structuralCount} turn-1 structural)"
            : $"{survivingCount} of {total}{(string.IsNullOrEmpty(noun) ? string.Empty : $" {noun}")} under-supported";

    /// <summary>
    /// Format a "~N noun" phrase with count-driven singular/plural.
    /// </summary>
    public static string ApproximatePhrase(string singular, double value)
    {
        int count = ApproximateCount(value);
        return string.Create(CultureInfo.InvariantCulture, $"~{count} {Pluralize(singular, count)}");
    }

    /// <summary>Shared disclosure line for the analyzer-only cheap-scry source credit.</summary>
    public static string ScrySourceCreditLine(int copies, double credit) => string.Create(
        CultureInfo.InvariantCulture,
        $"Scry source credit: +{credit:0.0} any-color sources ({copies} cheap scry {Pluralize("spell", copies)} × 0.2) — separate from the ≤2 MV ramp/draw land credit, so draw+scry cards can count in both places.");

    /// <summary>Format the advisory line shown when draw is below the community heuristic band.</summary>
    public static string DrawLightLine(ManabaseRampDrawBudget budget) => string.Create(
        CultureInfo.InvariantCulture,
        $"Draw looks light: ~{budget.DrawCount:0.#} draw pieces vs a {budget.TargetDrawMin}-{budget.TargetDrawMax} draw band - add ~{budget.DrawShort} (e.g. a repeatable card-draw enchantment). (community heuristic, not Karsten math)");

    /// <summary>Format the advisory line shown when draw exceeds the community heuristic band.</summary>
    public static string DrawHeavyLine(ManabaseRampDrawBudget budget) => string.Create(
        CultureInfo.InvariantCulture,
        $"Draw looks heavy: ~{budget.DrawCount:0.#} draw pieces vs a {budget.TargetDrawMin}-{budget.TargetDrawMax} draw band. (community heuristic, not Karsten math)");

    /// <summary>Format the community heuristic ramp and draw budget line.</summary>
    public static string BuildBudgetLine(ManabaseRampDrawBudget budget) => string.Create(
        CultureInfo.InvariantCulture,
        $"Ramp/draw: ~{budget.RampCount:0.#} ramp / ~{budget.DrawCount:0.#} draw vs a ~{budget.TargetRamp} ramp target for a ~MV{budget.Threshold:0.#} threshold ({BuildThresholdProxy(budget.ThresholdSource)}) and a {budget.TargetDrawMin}-{budget.TargetDrawMax} draw band (Command Zone template); ({budget.OverlapCount} do both). community heuristic, not Karsten math.");

    /// <summary>Describe the mana-value proxy used for the ramp threshold.</summary>
    public static string BuildThresholdProxy(ManabaseRampDrawThresholdSource thresholdSource) => thresholdSource switch
    {
        ManabaseRampDrawThresholdSource.CommanderManaValue => "the commander's mana value",
        _ => "the curve's 75th-percentile mana value (no single commander)",
    };
}
