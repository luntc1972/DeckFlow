namespace DeckFlow.Web.Services.Manabase;

/// <summary>
/// Persisted feature-flag keys that gate manabase analysis behavior. The Web feature-flag adapter
/// maps each analysis feature to its key; the CLI overlay, run service and packet service read them directly.
/// </summary>
public static class ManabaseAnalysisFlagKeys
{
    /// <summary>
    /// Flag key: bundles the settled sim-accuracy knobs (mana quantity, ramp-credit-v2,
    /// color-aware mulligan, land-ramp sim, health-band headline floor, pay-life untapped, and the
    /// conditional-untapped land census). MDFC land backs are modeled as real lands unconditionally
    /// (no longer gated by this flag). Seeded ON.
    /// </summary>
    public const string AccuracyFlagKey = "analysis.manabase.accuracy";

    /// <summary>
    /// MQ-health-band flag key: when enabled, the composite-weakest color's worst-spell cast %
    /// feeds the health-band verdict (Functional→Workable when below the mode's support threshold).
    /// Seeded OFF — promoted to ON after a full 9-deck calibration regression guard passes.
    /// </summary>
    public const string HealthBandCastabilityFlagKey = "analysis.manabase.health-band-castability";

    /// <summary>
    /// Phase-71 flag key: when enabled, Casual mode computes a deterministic plain-language verdict
    /// plus ramp/draw budget advisory; cEDH uses the same gate for UI glosses only. Seeded OFF.
    /// </summary>
    public const string PlainLanguageVerdictFlagKey = "analysis.manabase.plain-language-verdict";

    /// <summary>
    /// Phase-72 flag key: seeded OFF; gates the command-zone castability callout plus companion
    /// modeling in Casual mode.
    /// </summary>
    public const string CommanderCastabilityFlagKey = "analysis.manabase.commander-castability";

    /// <summary>
    /// Phase-75 flag key: seeded OFF; gates the tap-analyzer card on the mana base page plus the
    /// "Untapped Sources:" block in the paste artifact. Read fail-safe OFF; off = byte-identical output.
    /// </summary>
    public const string TapAnalyzerFlagKey = "analysis.manabase.tap-analyzer";

    /// <summary>
    /// Phase-81 flag key: seeded OFF; gates the opening-hand / mulligan-evaluator block on the mana
    /// base page plus the "Opening Hand (mulligan)" block in the paste artifact. Read fail-safe OFF;
    /// off = byte-identical output.
    /// </summary>
    public const string MulliganEvalFlagKey = "analysis.manabase.mulligan-eval";

    /// <summary>
    /// cEDH interaction-lens flag key: seeded ON; gates the cEDH-only early-interaction lens, the
    /// full castability-table exposure in cEDH mode, and the related prompt-artifact blocks. Read
    /// fail-safe OFF; off = byte-identical output.
    /// </summary>
    public const string CedhInteractionLensFlagKey = "analysis.manabase.cedh-interaction-lens";

    /// <summary>
    /// Plan-presence flag key: seeded OFF. Gates the "with a plan" opener stat; the role-classification
    /// I/O it shares with the cEDH interaction lens (batched category lookup + Commander Spellbook combo
    /// fetch) also runs when that lens flag is on in cEDH mode. Read fail-safe OFF.
    /// </summary>
    public const string PlanPresenceFlagKey = "analysis.manabase.plan-presence";

    /// <summary>
    /// cEDH three-shape opening-hand keep gate (explosive / early-engine / interaction-bridge) plus the
    /// casual curve-coverage read. Seeded OFF; flip after UAT. Off = byte-identical output.
    /// </summary>
    public const string KeepShapesFlagKey = "analysis.manabase.keep-shapes";

    /// <summary>
    /// Focused mid-power tier flag key: seeded OFF. Gates the third deck-type radio and the 85%
    /// color-support threshold path; off = byte-identical to Casual.
    /// </summary>
    public const string FocusedTierFlagKey = "analysis.manabase.focused-tier";

    /// <summary>
    /// Display-only source-list flag key: seeded OFF. Gates the nested source disclosures inside the
    /// untapped-sources lens; analyzer data stays unconditional and deterministic.
    /// </summary>
    public const string SourceListFlagKey = "analysis.manabase.source-list"; // Why: display-only; never mutates prompt or packet artifacts.

    /// <summary>
    /// Ritual-burst flag key: seeded OFF. Credits instant/sorcery rituals (Dark Ritual, Rite of Flame,
    /// Cabal Ritual) as one-shot burst mana in the castability sim, cEDH mode only. Read fail-safe OFF;
    /// off = byte-identical output.
    /// </summary>
    public const string RitualBurstFlagKey = "analysis.manabase.ritual-burst-mana";

    /// <summary>
    /// Ritual land-credit flag key: seeded OFF. Applies a cEDH-only strategic land-target credit
    /// for net-positive rituals. Deliberately separate from ritual-burst-mana, which changes only
    /// the tactical castability sim.
    /// </summary>
    public const string RitualLandCreditFlagKey = "analysis.manabase.ritual-land-credit";

    /// <summary>
    /// Cheap scry source-credit flag key: seeded ON. Adds 0.2 any-color effective sources per
    /// qualifying cheap scry spell copy, analyzer-only; castability and land target stay unchanged.
    /// </summary>
    public const string ScryCreditFlagKey = "analysis.manabase.scry-credit";

    /// <summary>
    /// Colorless/snow requirement flag key: seeded ON. Tracks true <c>{C}</c> and snow <c>{S}</c>
    /// costs as separate source categories in the analyzer and castability sim; off = byte-identical.
    /// </summary>
    public const string ColorlessSnowFlagKey = "analysis.manabase.colorless-snow";

    /// <summary>
    /// Restricted-lands flag key: seeded OFF. When enabled, the classifier applies the D-03
    /// composition-gated approximation for Cavern/Unclaimed/Ziggurat/Nykthos and surfaces the
    /// deck-level disclosure names; off = byte-identical historic output.
    /// </summary>
    public const string RestrictedLandsFlagKey = "analysis.manabase.restricted-lands";

    /// <summary>
    /// cEDH land-target flag key: seeded OFF. When enabled, cEDH uses the hybrid curve-anchored land
    /// target with an optional commander baseline nudge; off = byte-identical historic behavior.
    /// </summary>
    public const string CedhLandTargetFlagKey = "analysis.manabase.cedh-land-target";

    /// <summary>
    /// Community-baseline flag key: when ON, attaches the empirical per-bracket land baseline block
    /// to the result (display-only, beside Karsten). Seeded OFF; OFF → byte-identical output.
    /// </summary>
    public const string BaselineFlagKey = "analysis.manabase.baseline";
}
