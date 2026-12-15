using DeckFlow.Web.Services.FeatureFlags;

namespace DeckFlow.Web.Services.CutLab;

/// <summary>Provides the simulator's feature mode for the current request.</summary>
public interface ICutLabSimMode
{
    /// <summary>Whether the simulator uses the final roles from Cut Lab analysis.</summary>
    bool FinalRolesOn { get; }
}

/// <summary>Captures the final-roles flag on first use within the request.</summary>
internal sealed class CutLabSimMode(IFeatureFlagCache flags) : ICutLabSimMode
{
    private readonly Lazy<bool> _finalRolesOn = new(() =>
        flags.IsExplicitlyEnabled(CutLabSimPlanRoleMapper.SimFinalRolesFlagKey));

    /// <inheritdoc />
    public bool FinalRolesOn => _finalRolesOn.Value;
}
