using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Core.Integration;

namespace DeckFlow.Web.Services.Manabase;

/// <summary>
/// Web adapter for <see cref="IManabaseAnalysisFeatures"/>: maps each feature to its persisted flag key
/// and reads it fail-safe off from the feature flag cache snapshot.
/// </summary>
internal sealed class ManabaseAnalysisFeatureFlags : IManabaseAnalysisFeatures
{
    private readonly IFeatureFlagCache? _featureFlags;

    /// <summary>Creates the adapter. A null cache reads every feature as off.</summary>
    public ManabaseAnalysisFeatureFlags(IFeatureFlagCache? featureFlags)
    {
        _featureFlags = featureFlags;
    }

    /// <inheritdoc />
    public bool IsEnabled(ManabaseAnalysisFeature feature)
        // Why: a missing key reads off, unlike IFeatureFlagCache.IsEnabled, which defaults missing keys on.
        => _featureFlags.IsExplicitlyEnabled(KeyFor(feature));

    private static string KeyFor(ManabaseAnalysisFeature feature) => feature switch
    {
        ManabaseAnalysisFeature.Accuracy => ManabaseAnalysisFlagKeys.AccuracyFlagKey,
        ManabaseAnalysisFeature.CommanderCastability => ManabaseAnalysisFlagKeys.CommanderCastabilityFlagKey,
        ManabaseAnalysisFeature.TapAnalyzer => ManabaseAnalysisFlagKeys.TapAnalyzerFlagKey,
        ManabaseAnalysisFeature.MulliganEval => ManabaseAnalysisFlagKeys.MulliganEvalFlagKey,
        ManabaseAnalysisFeature.KeepShapes => ManabaseAnalysisFlagKeys.KeepShapesFlagKey,
        ManabaseAnalysisFeature.FocusedTier => ManabaseAnalysisFlagKeys.FocusedTierFlagKey,
        ManabaseAnalysisFeature.SourceList => ManabaseAnalysisFlagKeys.SourceListFlagKey,
        ManabaseAnalysisFeature.PlanPresence => ManabaseAnalysisFlagKeys.PlanPresenceFlagKey,
        ManabaseAnalysisFeature.CedhInteractionLens => ManabaseAnalysisFlagKeys.CedhInteractionLensFlagKey,
        ManabaseAnalysisFeature.RitualBurst => ManabaseAnalysisFlagKeys.RitualBurstFlagKey,
        ManabaseAnalysisFeature.RitualLandCredit => ManabaseAnalysisFlagKeys.RitualLandCreditFlagKey,
        ManabaseAnalysisFeature.ScryCredit => ManabaseAnalysisFlagKeys.ScryCreditFlagKey,
        ManabaseAnalysisFeature.ColorlessSnow => ManabaseAnalysisFlagKeys.ColorlessSnowFlagKey,
        ManabaseAnalysisFeature.RestrictedLands => ManabaseAnalysisFlagKeys.RestrictedLandsFlagKey,
        ManabaseAnalysisFeature.CedhLandTarget => ManabaseAnalysisFlagKeys.CedhLandTargetFlagKey,
        ManabaseAnalysisFeature.HealthBandCastability => ManabaseAnalysisFlagKeys.HealthBandCastabilityFlagKey,
        ManabaseAnalysisFeature.PlainLanguageVerdict => ManabaseAnalysisFlagKeys.PlainLanguageVerdictFlagKey,
        ManabaseAnalysisFeature.Baseline => ManabaseAnalysisFlagKeys.BaselineFlagKey,
        _ => throw new ArgumentOutOfRangeException(nameof(feature), feature, "Unknown manabase analysis feature."),
    };
}
