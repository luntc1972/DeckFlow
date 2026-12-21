using DeckFlow.Core.CutLab;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Core.Integration;

namespace DeckFlow.Web.Services.CutLab;

internal sealed class CutLabAnalysisFeatureFlags(IFeatureFlagCache? flags) : ICutLabAnalysisFeatures
{
    internal const string CommanderFloorsFlagKey = "analysis.cut-lab.commander-floors";

    // Require an explicit opt-in so a missing flag leaves commander floors disabled.
    public bool CommanderFloorsEnabled => flags.IsExplicitlyEnabled(CommanderFloorsFlagKey);

    public (bool TwinsEnabled, bool ProvenEquivalenceEnabled) ReadFindingFlags() =>
        CutLabStructuralFindings.ReadFlags(flags?.Snapshot());
}
