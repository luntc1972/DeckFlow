using DeckFlow.Core.Bracket;
using DeckFlow.Core.Manabase;
using DeckFlow.Web.Services.FeatureFlags;
using Microsoft.Extensions.Logging;
using DeckFlow.Core.Integration;

namespace DeckFlow.Web.Services.Manabase;

/// <summary>
/// Composes the Core <see cref="ManabaseRunService"/> from the raw Web adapters: the feature-flag cache
/// and the bracket classification service.
/// </summary>
internal static class ManabaseRunComposition
{
    /// <summary>Logger category the runner has always logged under (its former Web type name).</summary>
    internal const string LoggerCategory = "DeckFlow.Web.Services.Manabase.ManabaseRunService";

    /// <summary>Creates the runner over the analysis service and the Web feature and bracket adapters.</summary>
    /// <param name="manabaseAnalysisService">Mana-base analysis service the runner delegates to.</param>
    /// <param name="featureFlags">Feature-flag cache wrapped by the typed feature adapter.</param>
    /// <param name="bracketClassification">Bracket classification service wrapped by the floor adapter.</param>
    /// <param name="logger">Receives the bracket fail-open warning.</param>
    /// <returns>The Core runner wired to the Web adapters.</returns>
    public static ManabaseRunService Create(
        IManabaseAnalysisService manabaseAnalysisService,
        IFeatureFlagCache featureFlags,
        IBracketClassificationService bracketClassification,
        ILogger logger)
    {
        // Why: the old runner constructor required all four dependencies; keep failing at composition.
        ArgumentNullException.ThrowIfNull(manabaseAnalysisService);
        ArgumentNullException.ThrowIfNull(featureFlags);
        ArgumentNullException.ThrowIfNull(bracketClassification);
        ArgumentNullException.ThrowIfNull(logger);
        return new ManabaseRunService(
            manabaseAnalysisService,
            new ManabaseAnalysisFeatureFlags(featureFlags),
            new ManabaseBracketClassifier(bracketClassification),
            logger);
    }
}
