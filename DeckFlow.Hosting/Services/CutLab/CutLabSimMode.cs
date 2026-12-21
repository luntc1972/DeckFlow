using DeckFlow.Core.CutLab;
using DeckFlow.Web.Services.FeatureFlags;
using DeckFlow.Core.Integration;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Captures the final-roles flag on first use within the request.</summary>
internal sealed class CutLabSimMode(IFeatureFlagCache flags) : ICutLabSimMode
{
    private readonly Lazy<bool> _finalRolesOn = new(() =>
        flags.IsExplicitlyEnabled(CutLabSimPlanRoleMapper.SimFinalRolesFlagKey));

    /// <inheritdoc />
    public bool FinalRolesOn => _finalRolesOn.Value;
}
