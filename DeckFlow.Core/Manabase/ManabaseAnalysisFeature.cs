namespace DeckFlow.Core.Manabase;

/// <summary>
/// Identifies each feature decision the manabase analysis reads. Hosts own how a feature is stored
/// and resolved; the analysis only asks whether one is on.
/// </summary>
public enum ManabaseAnalysisFeature
{
    /// <summary>Bundles the settled sim-accuracy knobs (mana quantity, ramp credit, color-aware mulligan, headline floor).</summary>
    Accuracy,

    /// <summary>Casts-by-turn rows for the commander and companion.</summary>
    CommanderCastability,

    /// <summary>Tapped-land analyzer display.</summary>
    TapAnalyzer,

    /// <summary>Opening-hand mulligan evaluation.</summary>
    MulliganEval,

    /// <summary>Keep-shapes opening-hand statistic.</summary>
    KeepShapes,

    /// <summary>Focused-tier display.</summary>
    FocusedTier,

    /// <summary>Source-list display.</summary>
    SourceList,

    /// <summary>Plan-presence statistic and its plan-role tagging.</summary>
    PlanPresence,

    /// <summary>cEDH interaction lens.</summary>
    CedhInteractionLens,

    /// <summary>Ritual burst-mana credit.</summary>
    RitualBurst,

    /// <summary>Ritual land credit.</summary>
    RitualLandCredit,

    /// <summary>Scry credit.</summary>
    ScryCredit,

    /// <summary>Colorless snow-source handling.</summary>
    ColorlessSnow,

    /// <summary>Restricted-land handling.</summary>
    RestrictedLands,

    /// <summary>cEDH land-target recalibration.</summary>
    CedhLandTarget,

    /// <summary>Couples the health band to the simulated worst-color cast percentage.</summary>
    HealthBandCastability,

    /// <summary>Plain-language verdict and budget.</summary>
    PlainLanguageVerdict,

    /// <summary>Community baseline lookup.</summary>
    Baseline,
}
