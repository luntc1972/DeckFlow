using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.FeatureFlags;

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
        ManabaseAnalysisFeature.Accuracy => ManabaseAnalysisService.AccuracyFlagKey,
        ManabaseAnalysisFeature.CommanderCastability => ManabaseAnalysisService.CommanderCastabilityFlagKey,
        ManabaseAnalysisFeature.TapAnalyzer => ManabaseAnalysisService.TapAnalyzerFlagKey,
        ManabaseAnalysisFeature.MulliganEval => ManabaseAnalysisService.MulliganEvalFlagKey,
        ManabaseAnalysisFeature.KeepShapes => ManabaseAnalysisService.KeepShapesFlagKey,
        ManabaseAnalysisFeature.FocusedTier => ManabaseAnalysisService.FocusedTierFlagKey,
        ManabaseAnalysisFeature.SourceList => ManabaseAnalysisService.SourceListFlagKey,
        ManabaseAnalysisFeature.PlanPresence => ManabaseAnalysisService.PlanPresenceFlagKey,
        ManabaseAnalysisFeature.CedhInteractionLens => ManabaseAnalysisService.CedhInteractionLensFlagKey,
        ManabaseAnalysisFeature.RitualBurst => ManabaseAnalysisService.RitualBurstFlagKey,
        ManabaseAnalysisFeature.RitualLandCredit => ManabaseAnalysisService.RitualLandCreditFlagKey,
        ManabaseAnalysisFeature.ScryCredit => ManabaseAnalysisService.ScryCreditFlagKey,
        ManabaseAnalysisFeature.ColorlessSnow => ManabaseAnalysisService.ColorlessSnowFlagKey,
        ManabaseAnalysisFeature.RestrictedLands => ManabaseAnalysisService.RestrictedLandsFlagKey,
        ManabaseAnalysisFeature.CedhLandTarget => ManabaseAnalysisService.CedhLandTargetFlagKey,
        ManabaseAnalysisFeature.HealthBandCastability => ManabaseAnalysisService.HealthBandCastabilityFlagKey,
        ManabaseAnalysisFeature.PlainLanguageVerdict => ManabaseAnalysisService.PlainLanguageVerdictFlagKey,
        ManabaseAnalysisFeature.Baseline => ManabaseAnalysisService.BaselineFlagKey,
        _ => throw new ArgumentOutOfRangeException(nameof(feature), feature, "Unknown manabase analysis feature."),
    };
}
